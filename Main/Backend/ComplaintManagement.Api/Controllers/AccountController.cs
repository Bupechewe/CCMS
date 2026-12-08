using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Api.Middleware;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Validators;
using ComplaintManagement.Api.Errors;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Api.Security;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services.Accounts;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ComplaintManagement.Api.Filters;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
[NoStoreResponse]
public sealed class AccountController : ControllerBase
{
    /// <summary>The signed-in account and its organizations.</summary>
    /// <remarks>Access: Any signed-in account.</remarks>
    [ProducesResponseType<AccountResponse>(200)]
    [HttpGet("me")]
    public async Task<IResult> GetMe([FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        var user = AccountSession.GetUser(HttpContext);
        return Results.Ok(new
        {
            user.Id, user.FullName, user.Email, user.EmailConfirmed, user.IsActive,
            memberships = await AccountMemberships.ReadAsync(user.Id, db, ct)
        });
    }

    /// <summary>Change the display name.</summary>
    /// <remarks>Access: Any signed-in account.</remarks>
    [ProducesResponseType<AccountSummary>(200)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPatch("me/profile")]
    public async Task<IResult> PatchMeProfile([FromBody] UpdateProfile request, [FromServices] UserManager<User> users)
    {
        var errors = UpdateProfileValidator.Instance.Check(request);
        if (errors.Count > 0)
            return new ApiError(400, errors: errors);

        var user = AccountSession.GetUser(HttpContext);
        user.FullName = request.FullName!.Trim();
        var result = await users.UpdateAsync(user);
        return result.Succeeded ? Results.Ok(new { user.Id, user.FullName, user.Email }) : IdentityFailure(result);
    }

    /// <summary>Change the password and end other sessions.</summary>
    /// <remarks>Access: Any signed-in account.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("me/password")]
    [EnableRateLimiting("auth")]
    public async Task<IResult> PostMePassword([FromBody] ChangePassword request, [FromServices] UserManager<User> users)
    {
        var errors = ChangePasswordValidator.Instance.Check(request);
        if (errors.Count > 0)
            return new ApiError(400, errors: errors);

        var result = await users.ChangePasswordAsync(AccountSession.GetUser(HttpContext), request.CurrentPassword!, request.NewPassword!);
        return result.Succeeded ? Results.NoContent() : IdentityFailure(result);
    }

    /// <summary>Sign out everywhere.</summary>
    /// <remarks>Access: Any signed-in account.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("me/sessions/revoke")]
    public async Task<IResult> PostMeSessionsRevoke([FromServices] UserManager<User> users,
        [FromServices] IAccountAudit audit)
    {
        var user = AccountSession.GetUser(HttpContext);
        var result = await users.UpdateSecurityStampAsync(user);
        if (result.Succeeded)
            await audit.RecordAsync(AccountAuditEventTypes.SignedOut, user.Id,
                HttpContext.Connection.RemoteIpAddress?.ToString(), CorrelationId.Get(HttpContext),
                CancellationToken.None);
        return result.Succeeded ? Results.NoContent() : IdentityFailure(result);
    }

    private static IResult IdentityFailure(IdentityResult result) =>
        result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure))
            ? Results.Conflict()
            : new ApiError(400, errors: new Dictionary<string, string[]>
            {
                ["account"] = result.Errors.Select(e => e.Description).ToArray()
            });
}

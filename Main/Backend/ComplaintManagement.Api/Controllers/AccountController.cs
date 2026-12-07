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

    [HttpPatch("me/profile")]
    public async Task<IResult> PatchMeProfile([FromBody] UpdateProfile request, [FromServices] UserManager<User> users)
    {
        var name = request.FullName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 200)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["fullName"] = ["Enter a name containing 1–200 characters."]
            });

        var user = AccountSession.GetUser(HttpContext);
        user.FullName = name;
        var result = await users.UpdateAsync(user);
        return result.Succeeded ? Results.Ok(new { user.Id, user.FullName, user.Email }) : IdentityFailure(result);
    }

    [HttpPost("me/password")]
    [EnableRateLimiting("auth")]
    public async Task<IResult> PostMePassword([FromBody] ChangePassword request, [FromServices] UserManager<User> users)
    {
        if (string.IsNullOrEmpty(request.CurrentPassword) || string.IsNullOrEmpty(request.NewPassword) ||
            request.CurrentPassword.Length > 256 || request.NewPassword.Length > 256)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["password"] = ["Current and new passwords are required and can contain at most 256 characters."]
            });

        var result = await users.ChangePasswordAsync(AccountSession.GetUser(HttpContext), request.CurrentPassword, request.NewPassword);
        return result.Succeeded ? Results.NoContent() : IdentityFailure(result);
    }

    [HttpPost("me/sessions/revoke")]
    public async Task<IResult> PostMeSessionsRevoke([FromServices] UserManager<User> users)
    {
        var result = await users.UpdateSecurityStampAsync(AccountSession.GetUser(HttpContext));
        return result.Succeeded ? Results.NoContent() : IdentityFailure(result);
    }

    private static IResult IdentityFailure(IdentityResult result) =>
        result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure))
            ? Results.Conflict()
            : Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["account"] = result.Errors.Select(e => e.Description).ToArray()
            });

    public sealed record UpdateProfile(string? FullName);
    public sealed record ChangePassword(string? CurrentPassword, string? NewPassword);
}

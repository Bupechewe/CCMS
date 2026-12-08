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
using ComplaintManagement.Application.Common;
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
[AllowPlatformAccount]
public sealed class AccountController : ControllerBase
{
    /// <summary>The signed-in account and its organizations.</summary>
    /// <remarks>Access: Any signed-in account.</remarks>
    [ProducesResponseType<AccountResponse>(200)]
    [HttpGet("me")]
    [AllowBeforePasswordChange]
    [AllowBeforeTermsAcceptance]
    public async Task<IResult> GetMe([FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        var user = AccountSession.GetUser(HttpContext);
        return Results.Ok(new
        {
            user.Id, user.FullName, user.Email, user.EmailConfirmed, user.IsActive,
            memberships = await AccountMemberships.ReadAsync(user.Id, db, ct),
            suspendedOrganizations = await AccountMemberships.ReadSuspendedAsync(user.Id, db, ct),
            isPlatformAdmin = User.HasClaim(PlatformAccess.Claim, "true"),
            user.MustChangePassword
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
    [ProducesResponseType<ApiProblem>(423, "application/problem+json")]
    [HttpPost("me/password")]
    [AllowBeforePasswordChange]
    [AllowBeforeTermsAcceptance]
    [EnableRateLimiting("auth")]
    public async Task<IResult> PostMePassword([FromBody] ChangePassword request, [FromServices] UserManager<User> users,
        [FromServices] SignInManager<User> signIns, [FromServices] IAccountSessions sessions,
        [FromServices] IAccountCodeService codes, [FromServices] IAccountAudit audit, [FromServices] IApplicationDbContext db)
    {
        var errors = ChangePasswordValidator.Instance.Check(request);
        if (errors.Count > 0)
            return new ApiError(400, errors: errors);

        var user = AccountSession.GetUser(HttpContext);
        // Counted against the lockout like any other password check.
        var check = await signIns.CheckPasswordSignInAsync(user, request.CurrentPassword!, lockoutOnFailure: true);
        if (check.IsLockedOut)
            return new ApiError(423, "account_locked");
        if (!check.Succeeded)
            return IdentityFailure(IdentityResult.Failed(users.ErrorDescriber.PasswordMismatch()));
        if (user.MustChangePassword && request.NewPassword == request.CurrentPassword)
            return IdentityFailure(IdentityResult.Failed(new IdentityError
            {
                Code = "PasswordUnchanged", Description = "Choose a different password from the current one."
            }));

        var result = await users.ChangePasswordAsync(user, request.CurrentPassword!, request.NewPassword!);
        if (!result.Succeeded)
            return IdentityFailure(result);

        if (user.MustChangePassword)
        {
            user.MustChangePassword = false;
            await users.UpdateAsync(user);
        }

        await sessions.RevokeAllAsync(user.Id, CancellationToken.None);
        await codes.DiscardAsync(user.Id, CancellationToken.None);
        audit.Add(AccountAuditEventTypes.PasswordChanged, user.Id, HttpContext.ToRequestContext());
        await db.SaveChangesAsync(CancellationToken.None);
        SessionCookie.Clear(HttpContext);
        return Results.NoContent();
    }

    /// <summary>Sign out everywhere.</summary>
    /// <remarks>Access: Any signed-in account.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("me/sessions/revoke")]
    [AllowBeforePasswordChange]
    [AllowBeforeTermsAcceptance]
    public async Task<IResult> PostMeSessionsRevoke([FromServices] UserManager<User> users,
        [FromServices] IAccountAudit audit, [FromServices] IAccountSessions sessions)
    {
        var user = AccountSession.GetUser(HttpContext);
        var result = await users.UpdateSecurityStampAsync(user);
        if (!result.Succeeded)
            return IdentityFailure(result);

        await sessions.RevokeAllAsync(user.Id, CancellationToken.None);
        SessionCookie.Clear(HttpContext);
        await audit.RecordAsync(AccountAuditEventTypes.SignedOut, user.Id,
            HttpContext.Connection.RemoteIpAddress?.ToString(), CorrelationId.Get(HttpContext),
            CancellationToken.None);
        return Results.NoContent();
    }

    /// <summary>How many unused recovery codes the account has.</summary>
    /// <remarks>Access: Any signed-in account.</remarks>
    [ProducesResponseType<BackupCodeStatus>(200)]
    [HttpGet("me/backup-codes")]
    public async Task<IResult> GetMeBackupCodes([FromServices] IBackupCodeService backupCodes, CancellationToken ct) =>
        Results.Ok(await backupCodes.StatusAsync(AccountSession.GetUser(HttpContext).Id, ct));

    /// <summary>Create ten new recovery codes, shown this once. Earlier codes stop working.</summary>
    /// <remarks>Access: Any signed-in account, confirming its password.</remarks>
    [ProducesResponseType<BackupCodesResponse>(200)]
    [ProducesResponseType<ApiProblem>(423, "application/problem+json")]
    [HttpPost("me/backup-codes")]
    [SensitiveResponse]
    [EnableRateLimiting("auth")]
    public async Task<IResult> PostMeBackupCodes([FromBody] CreateBackupCodesRequest request,
        [FromServices] SignInManager<User> signIns, [FromServices] UserManager<User> users,
        [FromServices] IBackupCodeService backupCodes)
    {
        var errors = CreateBackupCodesRequestValidator.Instance.Check(request);
        if (errors.Count > 0)
            return new ApiError(400, errors: errors);

        var user = AccountSession.GetUser(HttpContext);
        var check = await signIns.CheckPasswordSignInAsync(user, request.CurrentPassword, lockoutOnFailure: true);
        if (check.IsLockedOut)
            return new ApiError(423, "account_locked");
        if (!check.Succeeded)
            return IdentityFailure(IdentityResult.Failed(users.ErrorDescriber.PasswordMismatch()));

        return Results.Ok(new
        {
            codes = await backupCodes.CreateAsync(user.Id, HttpContext.ToRequestContext(), HttpContext.RequestAborted)
        });
    }

    /// <summary>What deleting the account would involve: the grace period and any duties to hand over first.</summary>
    /// <remarks>Access: Any signed-in account.</remarks>
    [ProducesResponseType<AccountDeletionStatusResponse>(200)]
    [HttpGet("me/deletion")]
    [AllowBeforeTermsAcceptance]
    public async Task<IResult> GetMeDeletion([FromServices] IAccountDeletionService deletion, CancellationToken ct) =>
        Results.Ok(await deletion.StatusAsync(AccountSession.GetUser(HttpContext), ct));

    /// <summary>Delete the account: it is deactivated at once and anonymized after the grace period.</summary>
    /// <remarks>Access: Any signed-in account, confirming its password.</remarks>
    [ProducesResponseType<AccountDeletionScheduledResponse>(200)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [ProducesResponseType<ApiProblem>(423, "application/problem+json")]
    [HttpPost("me/deletion")]
    [AllowBeforeTermsAcceptance]
    [EnableRateLimiting("auth")]
    public async Task<IResult> PostMeDeletion([FromBody] DeleteAccountRequest request,
        [FromServices] SignInManager<User> signIns, [FromServices] UserManager<User> users,
        [FromServices] IAccountDeletionService deletion)
    {
        var errors = DeleteAccountRequestValidator.Instance.Check(request);
        if (errors.Count > 0)
            return new ApiError(400, errors: errors);

        var user = AccountSession.GetUser(HttpContext);
        var check = await signIns.CheckPasswordSignInAsync(user, request.CurrentPassword, lockoutOnFailure: true);
        if (check.IsLockedOut)
            return new ApiError(423, "account_locked");
        if (!check.Succeeded)
            return IdentityFailure(IdentityResult.Failed(users.ErrorDescriber.PasswordMismatch()));

        var result = await deletion.RequestAsync(HttpContext.ToRequestContext(), user, HttpContext.RequestAborted);
        if (result.Outcome == ServiceOutcome.Ok)
            SessionCookie.Clear(HttpContext);
        return result.ToHttpResult();
    }

    private static IResult IdentityFailure(IdentityResult result) =>
        result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure))
            ? Results.Conflict()
            : new ApiError(400, errors: new Dictionary<string, string[]>
            {
                ["account"] = result.Errors.Select(e => e.Description).ToArray()
            });
}

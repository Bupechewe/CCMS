using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Api.Middleware;
using ComplaintManagement.Application.Services.Accounts;
using ComplaintManagement.Application.Services.Legal;
using ComplaintManagement.Api.Filters;
using ComplaintManagement.Application.Validators;
using ComplaintManagement.Api.Errors;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Api.Security;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Infrastructure.Email;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using static ComplaintManagement.Api.Controllers.ControllerHelpers;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[SensitiveResponse]
[AllowPlatformAccount]
[AllowBeforePasswordChange]
public sealed class AuthController : ControllerBase
{
    private static readonly string PasswordRuleMessage =
        $"Use at least {AccountSecurityRules.MinimumPasswordLength} characters, including uppercase and lowercase letters, a number and a symbol.";

    /// <summary>Create an account and send the verification email.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<RegisteredResponse>(201)]
    [ProducesResponseType<ApiProblem>(503, "application/problem+json")]
    [HttpPost("auth/register")]
    [EnableRateLimiting("auth")]
    public async Task<IResult> Register([FromBody] RegisterRequest request, [FromServices] UserManager<User> userManager, [FromServices] IEmailService emailService, [FromServices] IOptions<EmailOptions> emailOptions, [FromServices] IApplicationDbContext db, [FromServices] ITermsService terms, CancellationToken ct)
    {
        var validation = RegisterRequestValidator.Instance.Check(request);
        if (validation.Count > 0)
            return new ApiError(400, errors: validation);

        if (request.AcceptedTerms != LegalService.PlatformVersionKey(PlatformLegalText.TermsVersion))
            return new ApiError(400, errors: new Dictionary<string, string[]>
            {
                ["acceptedTerms"] = ["Accept the current terms to create an account."]
            });

        var email = request.Email.Trim();
        if (request.InvitationToken is not null)
        {
            var invitation = await InvitationAccess.Pending(db, request.InvitationToken, DateTime.UtcNow)
                .AsNoTracking().SingleOrDefaultAsync(ct);
            if (invitation is null || !InvitationAccess.TryGetRole(invitation.Role, out _) ||
                !string.Equals(invitation.NormalizedEmail, userManager.NormalizeEmail(email), StringComparison.Ordinal))
                return new ApiError(400, "invitation_mismatch", "Use the invited email address and a current invitation.");
        }

        var user = new User
        {
            FullName = request.FullName.Trim(),
            Email = email,
            UserName = email,
            IsActive = true,
            EmailConfirmed = false
        };

        var registrationFailed = new ApiError(400, "registration_failed",
            "Registration could not be completed. Check your details and try again.");
        if (!await AccountEntry.MeetsPasswordPolicyAsync(userManager, user, request.Password))
            return registrationFailed;

        // New and already-registered addresses get the same response. Only the mailbox owner learns the difference.
        var alreadyRegistered = await userManager.FindByEmailAsync(email) is not null;
        if (alreadyRegistered)
        {
            AccountEntry.SpendPasswordHashingTime(userManager, request.Password);
        }
        else
        {
            try
            {
                var created = await userManager.CreateAsync(user, request.Password);
                if (!created.Succeeded)
                {
                    // A parallel request can register the address between the lookup and the insert.
                    alreadyRegistered = created.Errors.Any(error => error.Code is "DuplicateEmail" or "DuplicateUserName");
                    if (!alreadyRegistered)
                        return registrationFailed;
                }
                else
                {
                    await terms.RecordPlatformAsync(user.Id, ct);
                }
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
            {
                alreadyRegistered = true;
            }
        }

        try
        {
            if (alreadyRegistered)
                await SendExistingAccountNoticeAsync(email, emailService, emailOptions.Value, ct);
            else
                await SendVerificationEmailAsync(user, userManager, emailService, emailOptions.Value, ct,
                    request.ContinueTo, request.InvitationToken);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return new ApiError(503, "verification_email_unavailable",
                title: "Account created, but verification email could not be sent.",
                detail: "Request a new verification email from the sign-in page.");
        }

        return Results.Created("/api/auth/register", new
        {
            message = emailOptions.Value.UsesSandboxSmtp
                ? "Open the verification link in the Mailtrap Sandbox inbox before signing in."
                : "Open the verification link in your email before signing in.",
            email,
            emailConfirmed = false
        });
    }

    /// <summary>Confirm an email address with the emailed link.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<MessageOnlyResponse>(200)]
    [HttpPost("auth/confirm-email")]
    [EnableRateLimiting("auth")]
    public async Task<IResult> ConfirmEmail([FromBody] ConfirmEmailRequest request, [FromServices] UserManager<User> userManager)
    {
        var validation = ConfirmEmailRequestValidator.Instance.Check(request);
        if (validation.Count > 0)
            return new ApiError(400, errors: validation);

        if (!int.TryParse(request.UserId, out var userId))
            return new ApiError(400, "invalid_link", "Invalid verification request.");

        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return new ApiError(400, "invalid_link", "Invalid or expired verification link.");

        if (user.EmailConfirmed)
            return Results.Ok(new { message = "Email address is already verified." });

        try
        {
            var decoded = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(request.Token));
            var result = await userManager.ConfirmEmailAsync(user, decoded);
            if (!result.Succeeded)
                return new ApiError(400, "invalid_link", "Invalid or expired verification link.");
        }
        catch (FormatException)
        {
            return new ApiError(400, "invalid_link", "Invalid or expired verification link.");
        }

        return Results.Ok(new { message = "Email address verified. You can now sign in." });
    }

    /// <summary>Send the verification email again. The answer never says whether the account exists.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<MessageOnlyResponse>(200)]
    [HttpPost("auth/resend-verification")]
    [EnableRateLimiting("code-requests")]
    public IResult ResendVerification([FromBody] ResendVerificationRequest request, [FromServices] IAccountEmailQueue queue, [FromServices] IOptions<EmailOptions> emailOptions)
    {
        var validation = ResendVerificationRequestValidator.Instance.Check(request);
        if (validation.Count > 0)
            return new ApiError(400, errors: validation);

        var message = emailOptions.Value.UsesSandboxSmtp
            ? "If an unverified account exists for this email address, a verification link will be sent to the Mailtrap Sandbox inbox."
            : "If an unverified account exists for this email address, a verification link will be sent.";
        // The lookup and the email happen after the answer, which is the same and as quick for any address.
        var email = request.Email.Trim();
        queue.Enqueue(CorrelationId.Get(HttpContext), async (services, ct) =>
        {
            var users = services.GetRequiredService<UserManager<User>>();
            var user = await users.FindByEmailAsync(email);
            if (user is { IsActive: true, EmailConfirmed: false })
                await SendVerificationEmailAsync(user, users, services.GetRequiredService<IEmailService>(),
                    services.GetRequiredService<IOptions<EmailOptions>>().Value, ct);
        });

        return Results.Ok(new { message });
    }

    /// <summary>Email a six-digit password reset code. The answer never says whether the account exists.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<MessageOnlyResponse>(200)]
    [HttpPost("auth/forgot-password")]
    [EnableRateLimiting("code-requests")]
    public IResult ForgotPassword([FromBody] ForgotPasswordRequest request, [FromServices] IAccountEmailQueue queue)
    {
        var validation = ForgotPasswordRequestValidator.Instance.Check(request);
        if (validation.Count > 0)
            return new ApiError(400, errors: validation);

        var email = request.Email.Trim();
        var origin = Origin();
        queue.Enqueue(origin.CorrelationId, (services, ct) =>
            services.GetRequiredService<IPasswordResetService>().RequestAsync(email, origin, ct));
        return Results.Ok(new
        {
            message = "If an eligible account exists for this email address, a six-digit code will be sent to it."
        });
    }

    /// <summary>Set a new password with the emailed code.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<MessageOnlyResponse>(200)]
    [HttpPost("auth/reset-password")]
    [EnableRateLimiting("code-checks")]
    public async Task<IResult> ResetPassword([FromBody] ResetPasswordRequest request, [FromServices] IPasswordResetService resets, CancellationToken ct)
    {
        var validation = ResetPasswordRequestValidator.Instance.Check(request);
        if (validation.Count > 0)
            return new ApiError(400, errors: validation);

        return await resets.ResetAsync(request.Email.Trim(), request.Code, request.NewPassword,
            HttpContext.ToRequestContext(), ct) switch
        {
            PasswordResetResult.Succeeded => Results.Ok(new { message = "Password reset successfully. You can now sign in." }),
            PasswordResetResult.WeakPassword => new ApiError(400, "password_rejected", PasswordRuleMessage),
            _ => new ApiError(400, "invalid_code", "That code is not correct or has expired. Request a new code.")
        };
    }

    /// <summary>Begin account recovery with a recovery code: a confirmation code goes to the new email.</summary>
    /// <remarks>Access: Anyone, signed in or not. The answer is the same whatever the details are.</remarks>
    [ProducesResponseType<MessageOnlyResponse>(200)]
    [HttpPost("auth/recover/start")]
    [EnableRateLimiting("code-requests")]
    public IResult RecoverStart([FromBody] RecoverStartRequest request, [FromServices] IAccountEmailQueue queue)
    {
        var validation = RecoverStartRequestValidator.Instance.Check(request);
        if (validation.Count > 0)
            return new ApiError(400, errors: validation);

        var origin = Origin();
        queue.Enqueue(origin.CorrelationId, (services, ct) =>
            services.GetRequiredService<IAccountRecoveryService>().StartAsync(request, origin, ct));
        return Results.Ok(new
        {
            message = "If those details are correct, a six-digit code has been sent to the new email address."
        });
    }

    /// <summary>Finish account recovery: use up the recovery code, set the new email and password.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<MessageOnlyResponse>(200)]
    [HttpPost("auth/recover/complete")]
    [EnableRateLimiting("code-checks")]
    public async Task<IResult> RecoverComplete([FromBody] RecoverCompleteRequest request, [FromServices] IAccountRecoveryService recovery, CancellationToken ct)
    {
        var validation = RecoverCompleteRequestValidator.Instance.Check(request);
        if (validation.Count > 0)
            return new ApiError(400, errors: validation);

        return await recovery.CompleteAsync(request, HttpContext.ToRequestContext(), ct) switch
        {
            RecoveryResult.Succeeded => Results.Ok(new { message = "Your account is recovered. Sign in with your new email address and password." }),
            RecoveryResult.WeakPassword => new ApiError(400, "password_rejected", PasswordRuleMessage),
            _ => new ApiError(400, "recovery_failed",
                "Those details could not be confirmed. Check the recovery code and the emailed code, or start again.")
        };
    }

    /// <summary>Sign in and receive an access token.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<SignInResponse>(200)]
    [ProducesResponseType<ApiProblem>(401, "application/problem+json")]
    [ProducesResponseType<ApiProblem>(403, "application/problem+json")]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [ProducesResponseType<ApiProblem>(423, "application/problem+json")]
    [HttpPost("auth/login")]
    [EnableRateLimiting("sign-in")]
    public async Task<IResult> Login([FromBody] LoginRequest request, [FromServices] UserManager<User> userManager, [FromServices] SignInManager<User> signInManager, [FromServices] ILogger<Program> logger, [FromServices] IAccountAudit audit, [FromServices] SignInThrottle throttle, [FromServices] ISignInGuard guard, [FromServices] IAccountSessions sessions, [FromServices] IAccountDeletionService deletion)
    {
        HttpContext.Response.Headers.CacheControl = "private, no-store";
        var validation = LoginRequestValidator.Instance.Check(request);
        if (validation.Count > 0)
            return new ApiError(400, errors: validation);

        var email = request.Email.Trim();
        // Counted for unknown identifiers too, so the limit says nothing about which accounts exist.
        if (!throttle.TryAcquire(email))
        {
            HttpContext.Response.Headers.RetryAfter = "60";
            return new ApiError(429);
        }

        var user = await userManager.FindByEmailAsync(email);
        // Only someone who knows the password learns that an account is suspended.
        if (user is { SuspendedAt: not null })
        {
            var refused = await CheckSuspendedPassword(user, request.Password, userManager, guard, audit);
            logger.LogInformation("Account sign-in denied.");
            if (refused is not null) return refused;
            await Audit(audit, AccountAuditEventTypes.SignInFailed, user.Id);
            return new ApiError(403, "account_suspended",
                "This account has been suspended by the platform administrator. You cannot sign in until it is restored. " +
                "Contact the platform administrator if you think this is a mistake.");
        }

        // As with suspension, only someone who knows the password learns that deletion is pending.
        if (user is { DeletionRequestedAt: not null } &&
            await deletion.CancellableUntilAsync(user, HttpContext.RequestAborted) is { } cancelBy)
        {
            var refused = await CheckPendingDeletionPassword(user, request.Password, userManager, signInManager, audit);
            logger.LogInformation("Account sign-in denied.");
            if (refused is not null) return refused;
            await Audit(audit, AccountAuditEventTypes.SignInFailed, user.Id);
            return new ApiError(403, "deletion_pending",
                $"This account is deactivated and will be deleted on {deletion.DateText(cancelBy)}. Cancel the deletion to keep it.",
                body: new { cancelBy });
        }

        if (user is null || !user.IsActive)
        {
            AccountEntry.SpendPasswordHashingTime(userManager, request.Password);
            logger.LogInformation("Account sign-in denied.");
            await Audit(audit, AccountAuditEventTypes.SignInFailed, user?.Id);
            return InvalidCredentials();
        }

        // Read before the password check, to tell the attempt that causes a lock from later ones.
        var wasLockedOut = await userManager.IsLockedOutAsync(user);
        if (!await userManager.IsEmailConfirmedAsync(user))
        {
            var unconfirmed = await AccountEntry.CheckUnconfirmedAsync(userManager, user, request.Password);
            logger.LogInformation("Account sign-in denied.");
            await AuditFailure(audit, userManager, user, wasLockedOut);
            return unconfirmed switch
            {
                UnconfirmedSignIn.VerificationRequired =>
                    new ApiError(403, "email_not_verified", "Verify your email address before signing in."),
                UnconfirmedSignIn.LockedOut => await Locked(userManager, user),
                _ => InvalidCredentials()
            };
        }

        var signIn = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!signIn.Succeeded)
        {
            logger.LogInformation("Account sign-in denied.");
            await AuditFailure(audit, userManager, user, wasLockedOut);
            if (signIn.IsLockedOut)
                return await Locked(userManager, user);
            return InvalidCredentials();
        }

        if (string.IsNullOrEmpty(user.SecurityStamp))
        {
            var initialized = await userManager.UpdateSecurityStampAsync(user);
            if (!initialized.Succeeded)
                return new ApiError(409, "account_changed", "Account details changed during sign-in. Try again.");
        }

        logger.LogInformation("Account {UserId} signed in.", user.Id);
        await Audit(audit, AccountAuditEventTypes.SignInSucceeded, user.Id);
        var session = await sessions.StartAsync(user, HttpContext.RequestAborted);
        return await SessionIssuer.RespondAsync(HttpContext, session);
    }

    /// <summary>Cancel a pending account deletion, proving ownership with the email and password.</summary>
    /// <remarks>Access: Anyone, signed in or not. Anything but a cancellable account and its password gets the same answer.</remarks>
    [ProducesResponseType<MessageOnlyResponse>(200)]
    [ProducesResponseType<ApiProblem>(401, "application/problem+json")]
    [ProducesResponseType<ApiProblem>(423, "application/problem+json")]
    [HttpPost("auth/cancel-deletion")]
    [EnableRateLimiting("sign-in")]
    public async Task<IResult> CancelDeletion([FromBody] CancelDeletionRequest request, [FromServices] UserManager<User> userManager, [FromServices] SignInManager<User> signInManager, [FromServices] IAccountAudit audit, [FromServices] SignInThrottle throttle, [FromServices] IAccountDeletionService deletion)
    {
        var validation = CancelDeletionRequestValidator.Instance.Check(request);
        if (validation.Count > 0)
            return new ApiError(400, errors: validation);

        var email = request.Email.Trim();
        if (!throttle.TryAcquire(email))
        {
            HttpContext.Response.Headers.RetryAfter = "60";
            return new ApiError(429);
        }

        var user = await userManager.FindByEmailAsync(email);
        if (user is null || await deletion.CancellableUntilAsync(user, HttpContext.RequestAborted) is null)
        {
            AccountEntry.SpendPasswordHashingTime(userManager, request.Password);
            return InvalidCredentials();
        }

        var refused = await CheckPendingDeletionPassword(user, request.Password, userManager, signInManager, audit);
        if (refused is not null) return refused;
        return await deletion.CancelAsync(HttpContext.ToRequestContext(), user, HttpContext.RequestAborted)
            ? Results.Ok(new { message = "The deletion is cancelled. Sign in to continue." })
            : InvalidCredentials();
    }

    /// <summary>Exchange the refresh cookie for a new access token and a new refresh cookie.</summary>
    /// <remarks>Access: a signed-in browser. Needs its refresh cookie and the X-CCMS-Session header.</remarks>
    [ProducesResponseType<SignInResponse>(200)]
    [ProducesResponseType<ApiProblem>(401, "application/problem+json")]
    [ProducesResponseType<ApiProblem>(403, "application/problem+json")]
    [HttpPost("auth/refresh")]
    [EnableRateLimiting("refresh")]
    public async Task<IResult> Refresh([FromServices] IAccountSessions sessions, [FromServices] IConfiguration configuration)
    {
        HttpContext.Response.Headers.CacheControl = "private, no-store";
        if (!SessionCookie.ComesFromTheApplication(Request, configuration))
            return new ApiError(403, "cross_site_request", "This request did not come from the application.");

        var token = Request.Cookies[SessionCookie.Name];
        var session = token is null
            ? null
            : await sessions.RefreshAsync(token, HttpContext.ToRequestContext(), HttpContext.RequestAborted);
        if (session is null)
        {
            if (token is not null) SessionCookie.Clear(HttpContext);
            return new ApiError(401, "session_ended", "Your session has ended. Sign in again.");
        }

        return await SessionIssuer.RespondAsync(HttpContext, session);
    }

    // What queued work may keep: nothing that belongs to the request, which will have ended.
    private RequestContext Origin() => new()
    {
        User = new ClaimsPrincipal(),
        IpAddress = HttpContext.Connection.RemoteIpAddress?.ToString(),
        CorrelationId = CorrelationId.Get(HttpContext)
    };

    // The same answer for an unknown address and a wrong password, so neither reveals the other.
    private static ApiError InvalidCredentials() =>
        new(401, "invalid_credentials", "The email or password is incorrect.");

    private async Task<ApiError> Locked(UserManager<User> users, User user)
    {
        var until = await users.GetLockoutEndDateAsync(user) ?? DateTimeOffset.UtcNow;
        var seconds = Math.Max(1, (int)Math.Ceiling((until - DateTimeOffset.UtcNow).TotalSeconds));
        var minutes = (int)Math.Ceiling(seconds / 60d);
        HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        return new ApiError(423, "account_locked",
            $"This account is temporarily locked. Try again in {minutes} minute{(minutes == 1 ? "" : "s")}.",
            title: "Account temporarily locked.", body: new { retryAfterSeconds = seconds });
    }

    // Null when the password is right. The account cannot sign in, so Identity's sign-in check is not used, but it
    // locks and answers like any other: while it is locked, not even the right password is confirmed.
    private async Task<ApiError?> CheckSuspendedPassword(User user, string password, UserManager<User> users,
        ISignInGuard guard, IAccountAudit audit)
    {
        var locked = await users.IsLockedOutAsync(user);
        if (!locked && await users.CheckPasswordAsync(user, password))
        {
            await users.ResetAccessFailedCountAsync(user);
            return null;
        }

        if (!locked)
        {
            await guard.RecordFailureAsync(user, HttpContext.ToRequestContext(), HttpContext.RequestAborted);
            locked = await users.IsLockedOutAsync(user);
        }

        await Audit(audit, AccountAuditEventTypes.SignInFailed, user.Id);
        return locked ? await Locked(users, user) : InvalidCredentials();
    }

    // Null when the password is right. Wrong attempts count towards the lockout like any other.
    private async Task<IResult?> CheckPendingDeletionPassword(User user, string password, UserManager<User> users,
        SignInManager<User> signIns, IAccountAudit audit)
    {
        var wasLockedOut = await users.IsLockedOutAsync(user);
        var check = await signIns.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (check.Succeeded) return null;
        await AuditFailure(audit, users, user, wasLockedOut);
        return check.IsLockedOut ? await Locked(users, user) : InvalidCredentials();
    }

    private Task Audit(IAccountAudit audit, string eventType, int? userId) =>
        audit.RecordAsync(eventType, userId, HttpContext.Connection.RemoteIpAddress?.ToString(),
            CorrelationId.Get(HttpContext), HttpContext.RequestAborted);

    private async Task AuditFailure(IAccountAudit audit, UserManager<User> users, User user, bool wasLockedOut)
    {
        await Audit(audit, AccountAuditEventTypes.SignInFailed, user.Id);
        if (!wasLockedOut && await users.IsLockedOutAsync(user))
            await Audit(audit, AccountAuditEventTypes.AccountLockedOut, user.Id);
    }
}

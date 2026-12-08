using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Api.Middleware;
using ComplaintManagement.Application.Services.Accounts;
using ComplaintManagement.Api.Filters;
using ComplaintManagement.Application.Validators;
using ComplaintManagement.Api.Errors;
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
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using static ComplaintManagement.Api.Controllers.ControllerHelpers;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[EnableRateLimiting("auth")]
[SensitiveResponse]
public sealed class AuthController : ControllerBase
{
    /// <summary>Create an account and send the verification email.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<RegisteredResponse>(201)]
    [ProducesResponseType<ApiProblem>(503, "application/problem+json")]
    [HttpPost("auth/register")]
    public async Task<IResult> Register([FromBody] RegisterRequest request, [FromServices] UserManager<User> userManager, [FromServices] IEmailService emailService, [FromServices] IOptions<EmailOptions> emailOptions, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        var validation = RegisterRequestValidator.Instance.Check(request);
        if (validation.Count > 0)
            return new ApiError(400, errors: validation);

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
    public async Task<IResult> ResendVerification([FromBody] ResendVerificationRequest request, [FromServices] UserManager<User> userManager, [FromServices] IEmailService emailService, [FromServices] IOptions<EmailOptions> emailOptions, [FromServices] ILogger<Program> logger, CancellationToken ct)
    {
        var validation = ResendVerificationRequestValidator.Instance.Check(request);
        if (validation.Count > 0)
            return new ApiError(400, errors: validation);

        var message = emailOptions.Value.UsesSandboxSmtp
            ? "If an unverified account exists for this email address, a verification link will be sent to the Mailtrap Sandbox inbox."
            : "If an unverified account exists for this email address, a verification link will be sent.";
        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is { IsActive: true, EmailConfirmed: false })
        {
            try
            {
                await SendVerificationEmailAsync(user, userManager, emailService, emailOptions.Value, ct);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning("A verification email could not be resent.");
            }
        }

        return Results.Ok(new { message });
    }

    /// <summary>Send a password reset link. The answer never says whether the account exists.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<MessageOnlyResponse>(200)]
    [HttpPost("auth/forgot-password")]
    public async Task<IResult> ForgotPassword([FromBody] ForgotPasswordRequest request, [FromServices] UserManager<User> userManager, [FromServices] IEmailService emailService, [FromServices] IOptions<EmailOptions> emailOptions, [FromServices] ILogger<Program> logger, CancellationToken ct)
    {
        var validation = ForgotPasswordRequestValidator.Instance.Check(request);
        if (validation.Count > 0)
            return new ApiError(400, errors: validation);

        const string responseMessage =
            "If an eligible account exists for this email address, a password reset link will be sent.";

        var user = await userManager.FindByEmailAsync(request.Email.Trim());

        if (user is null || !user.IsActive || !user.EmailConfirmed)
            return Results.Ok(new { message = responseMessage });

        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

        var baseUrl = emailOptions.Value.VerificationBaseUrl.TrimEnd('/');
        var resetUrl = QueryHelpers.AddQueryString(
            $"{baseUrl}/reset-password",
            new Dictionary<string, string?>
            {
                ["userId"] = user.Id.ToString(),
                ["token"] = encodedToken
            });

        try
        {
            var safeUrl = HtmlEncoder.Default.Encode(resetUrl);

            await emailService.SendEmailAsync(
                user.Email!,
                "Reset your Complaint Management System password",
                "<p>We received a request to reset your password.</p>" +
                $"<p><a href=\"{safeUrl}\">Reset your password</a></p>" +
                "<p>This link expires in 24 hours. " +
                "If you did not request this change, ignore this email.</p>",
                ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Do not expose account existence or email-delivery failures to callers.
            // Do not log the recipient, reset token, or reset URL.
            logger.LogWarning(
                "A password recovery email could not be delivered.");
        }

        return Results.Ok(new { message = responseMessage });
    }

    /// <summary>Set a new password with the emailed link.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<MessageOnlyResponse>(200)]
    [HttpPost("auth/reset-password")]
    public async Task<IResult> ResetPassword([FromBody] ResetPasswordRequest request, [FromServices] UserManager<User> userManager)
    {
        var validation = ResetPasswordRequestValidator.Instance.Check(request);
        if (validation.Count > 0)
            return new ApiError(400, errors: validation);

        const string invalidRequestMessage =
            "The password reset request is invalid or expired.";

        if (!int.TryParse(request.UserId, out var userId))
            return new ApiError(400, "invalid_link", invalidRequestMessage);

        var user = await userManager.FindByIdAsync(userId.ToString());

        if (user is null || !user.IsActive || !user.EmailConfirmed)
            return new ApiError(400, "invalid_link", invalidRequestMessage);

        string decodedToken;

        try
        {
            decodedToken = Encoding.UTF8.GetString(
                WebEncoders.Base64UrlDecode(request.Token));
        }
        catch (FormatException)
        {
            return new ApiError(400, "invalid_link", invalidRequestMessage);
        }

        var result = await userManager.ResetPasswordAsync(
            user, decodedToken, request.NewPassword);

        if (!result.Succeeded)
            return new ApiError(400, "invalid_link", invalidRequestMessage);

        return Results.Ok(new
        {
            message = "Password reset successfully. You can now sign in."
        });
    }

    /// <summary>Sign in and receive an access token.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<SignInResponse>(200)]
    [ProducesResponseType<ApiProblem>(401, "application/problem+json")]
    [ProducesResponseType<ApiProblem>(403, "application/problem+json")]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [ProducesResponseType<ApiProblem>(423, "application/problem+json")]
    [HttpPost("auth/login")]
    public async Task<IResult> Login([FromBody] LoginRequest request, [FromServices] UserManager<User> userManager, [FromServices] SignInManager<User> signInManager, [FromServices] IConfiguration configuration, [FromServices] ILogger<Program> logger, [FromServices] IAccountAudit audit)
    {
        HttpContext.Response.Headers.CacheControl = "private, no-store";
        var validation = LoginRequestValidator.Instance.Check(request);
        if (validation.Count > 0)
            return new ApiError(400, errors: validation);

        var email = request.Email.Trim();
        var user = await userManager.FindByEmailAsync(email);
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
                UnconfirmedSignIn.LockedOut =>
                    new ApiError(423, "account_locked", title: "Account temporarily locked."),
                _ => InvalidCredentials()
            };
        }

        var signIn = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!signIn.Succeeded)
        {
            logger.LogInformation("Account sign-in denied.");
            await AuditFailure(audit, userManager, user, wasLockedOut);
            if (signIn.IsLockedOut)
                return new ApiError(423, "account_locked", title: "Account temporarily locked.");
            return InvalidCredentials();
        }

        if (string.IsNullOrEmpty(user.SecurityStamp))
        {
            var initialized = await userManager.UpdateSecurityStampAsync(user);
            if (!initialized.Succeeded)
                return new ApiError(409, "account_changed", "Account details changed during sign-in. Try again.");
        }

        var now = DateTime.UtcNow;
        var expires = now.AddMinutes(30);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email!),
            new(JwtRegisteredClaimNames.Name, user.FullName),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(AccountSession.VersionClaim, AccountSession.GetVersion(user.SecurityStamp!))
        };
        var key = new SymmetricSecurityKey(Convert.FromBase64String(configuration["Jwt:SigningKey"]!));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: configuration["Jwt:Issuer"],
            audience: configuration["Jwt:Audience"],
            claims: claims,
            notBefore: now,
            expires: expires,
            signingCredentials: credentials);

        logger.LogInformation("Account {UserId} signed in.", user.Id);
        await Audit(audit, AccountAuditEventTypes.SignInSucceeded, user.Id);
        return Results.Ok(new
        {
            accessToken = new JwtSecurityTokenHandler().WriteToken(token),
            tokenType = "Bearer",
            expiresAt = expires,
            user = new { user.Id, user.FullName, user.Email }
        });
    }

    // The same answer for an unknown address and a wrong password, so neither reveals the other.
    private static ApiError InvalidCredentials() =>
        new(401, "invalid_credentials", "The email or password is incorrect.");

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

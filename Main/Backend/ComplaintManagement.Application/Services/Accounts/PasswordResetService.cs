using System.Text.Encodings.Web;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Application.Services.Accounts;

public enum PasswordResetResult { Succeeded, WeakPassword, InvalidCode }

public interface IPasswordResetService
{
    /// <summary>
    /// Emails a code when the account may reset its password and none was sent in the last minute.
    /// Callers that answer the public must not reveal the result.
    /// </summary>
    Task<bool> SendCodeAsync(User user, CancellationToken ct, string? introduction = null);

    Task RequestAsync(string email, RequestContext origin, CancellationToken ct);

    Task<PasswordResetResult> ResetAsync(string email, string code, string newPassword, RequestContext origin, CancellationToken ct);
}

public sealed class PasswordResetService(
    UserManager<User> users, IAccountCodeService codes, IAccountSessions sessions, IAccountAudit audit,
    IApplicationDbContext db, IEmailService email, IOptions<EmailOptions> emailOptions,
    ILogger<PasswordResetService> logger) : IPasswordResetService
{
    /// <summary>A new platform administrator proves the address by using the code, so it need not be verified yet.</summary>
    public static bool MayReset(User? user) =>
        user is { IsActive: true } && (user.EmailConfirmed || user.IsPlatformAccount);

    public async Task<bool> SendCodeAsync(User user, CancellationToken ct, string? introduction = null)
    {
        if (!MayReset(user)) return false;
        var code = await codes.IssueAsync(user.Id, AccountCodePurposes.PasswordReset, null, ct);
        if (code is null) return false;

        var link = HtmlEncoder.Default.Encode($"{emailOptions.Value.VerificationBaseUrl.TrimEnd('/')}/reset-password");
        try
        {
            // The code is the one secret that has to travel by email; it is never logged or returned.
            await email.SendEmailAsync(user.Email!, "Your Complaint Management System password code",
                (introduction is null ? "" : $"<p>{HtmlEncoder.Default.Encode(introduction)}</p>") +
                "<p>Use this code to set a new password:</p>" +
                $"<p style=\"font-size:24px;letter-spacing:4px\"><strong>{code}</strong></p>" +
                $"<p><a href=\"{link}\">Open the password page</a></p>" +
                $"<p>The code expires in {(int)AccountSecurityRules.CodeLifetime.TotalMinutes} minutes. " +
                "If you did not ask for it, ignore this email.</p>", ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Do not log the recipient or the code.
            logger.LogWarning("A password recovery email could not be delivered.");
            return false;
        }

        return true;
    }

    public async Task RequestAsync(string emailAddress, RequestContext origin, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(emailAddress);
        if (user is null || !MayReset(user)) return;
        audit.Add(AccountAuditEventTypes.PasswordResetRequested, user.Id, origin);
        await db.SaveChangesAsync(ct);
        await SendCodeAsync(user, ct);
    }

    public async Task<PasswordResetResult> ResetAsync(
        string emailAddress, string code, string newPassword, RequestContext origin, CancellationToken ct)
    {
        // Checked before the account is looked up, so the answer is the same for any address and no try is spent.
        if (!await AccountEntry.MeetsPasswordPolicyAsync(users, new User(), newPassword))
            return PasswordResetResult.WeakPassword;

        var user = await users.FindByEmailAsync(emailAddress);
        if (user is null || !MayReset(user) ||
            !await codes.RedeemAsync(user.Id, AccountCodePurposes.PasswordReset, code, null, ct))
            return PasswordResetResult.InvalidCode;

        if (string.IsNullOrEmpty(user.SecurityStamp)) await users.UpdateSecurityStampAsync(user);
        var token = await users.GeneratePasswordResetTokenAsync(user);
        if (!(await users.ResetPasswordAsync(user, token, newPassword)).Succeeded)
            return PasswordResetResult.InvalidCode;

        // The person has shown control of the address, so a lock from wrong guesses no longer protects anything.
        user.EmailConfirmed = true;
        user.MustChangePassword = false;
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        await users.UpdateAsync(user);
        await sessions.RevokeAllAsync(user.Id, ct);
        audit.Add(AccountAuditEventTypes.PasswordReset, user.Id, origin);
        await db.SaveChangesAsync(ct);
        return PasswordResetResult.Succeeded;
    }
}

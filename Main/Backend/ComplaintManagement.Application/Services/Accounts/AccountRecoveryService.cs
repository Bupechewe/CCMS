using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace ComplaintManagement.Application.Services.Accounts;

public enum RecoveryResult { Succeeded, WeakPassword, Failed }

/// <summary>
/// Getting back into an account whose email is lost, with a recovery code saved in advance. There is no other
/// way in: without a code the account cannot be recovered.
/// </summary>
public interface IAccountRecoveryService
{
    /// <summary>
    /// For the right code, emails a confirmation code to the new address. The caller answers the same way
    /// whatever happened.
    /// </summary>
    Task StartAsync(RecoverStartRequest request, RequestContext origin, CancellationToken ct);

    Task<RecoveryResult> CompleteAsync(RecoverCompleteRequest request, RequestContext origin, CancellationToken ct);
}

public sealed class AccountRecoveryService(
    UserManager<User> users, IBackupCodeService backupCodes, IAccountCodeService codes, ISignInGuard guard,
    IAccountSessions sessions, IAccountAudit audit, IApplicationDbContext db, IEmailService email,
    ILogger<AccountRecoveryService> logger) : IAccountRecoveryService
{
    public async Task StartAsync(RecoverStartRequest request, RequestContext origin, CancellationToken ct)
    {
        var (user, codeId) = await MatchAsync(request, origin, ct);
        if (user is null || codeId is null) return;

        var newEmail = request.NewEmail.Trim();
        if (await TakenAsync(user, newEmail))
        {
            await TrySendAsync(newEmail, "Complaint Management System account",
                "<p>Someone tried to move another account to this email address. This address already has an account, " +
                "so nothing was changed.</p>", ct);
            return;
        }

        var code = await codes.IssueAsync(user.Id, AccountCodePurposes.RecoveryEmail, newEmail, ct);
        if (code is null) return;
        await TrySendAsync(newEmail, "Confirm your new email address",
            "<p>Use this code to confirm this address for your Complaint Management System account:</p>" +
            $"<p style=\"font-size:24px;letter-spacing:4px\"><strong>{code}</strong></p>" +
            $"<p>The code expires in {(int)AccountSecurityRules.CodeLifetime.TotalMinutes} minutes. " +
            "If you did not ask for it, ignore this email.</p>", ct);
    }

    public async Task<RecoveryResult> CompleteAsync(RecoverCompleteRequest request, RequestContext origin, CancellationToken ct)
    {
        // Checked before the account is looked up, so the answer is the same for any address.
        if (!await AccountEntry.MeetsPasswordPolicyAsync(users, new User(), request.NewPassword))
            return RecoveryResult.WeakPassword;

        var (user, codeId) = await MatchAsync(request, origin, ct);
        var newEmail = request.NewEmail.Trim();
        if (user is null || codeId is null ||
            !await codes.RedeemAsync(user.Id, AccountCodePurposes.RecoveryEmail, request.EmailCode, newEmail, ct) ||
            await TakenAsync(user, newEmail))
            return RecoveryResult.Failed;

        var oldEmail = user.Email!;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            if (!await backupCodes.ConsumeAsync(codeId.Value, ct)) return RecoveryResult.Failed;

            user.Email = newEmail;
            user.UserName = newEmail;
            user.EmailConfirmed = true;
            user.MustChangePassword = false;
            user.LockoutEnd = null;
            user.AccessFailedCount = 0;
            if (string.IsNullOrEmpty(user.SecurityStamp)) await users.UpdateSecurityStampAsync(user);
            if (!(await users.UpdateAsync(user)).Succeeded) return RecoveryResult.Failed;
            var token = await users.GeneratePasswordResetTokenAsync(user);
            if (!(await users.ResetPasswordAsync(user, token, request.NewPassword)).Succeeded) return RecoveryResult.Failed;

            await sessions.RevokeAllAsync(user.Id, ct);
            await codes.DiscardAsync(user.Id, ct);
            audit.Add(AccountAuditEventTypes.AccountRecovered, user.Id, origin,
                details: "Recovery code used; email and password changed");
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        logger.LogWarning("Account {UserId} was recovered with a recovery code.", user.Id);
        await TrySendAsync(oldEmail, "Your account email was changed",
            "<p>A recovery code was used to change the email address and password of your Complaint Management " +
            "System account, and every device was signed out. If this was not you, contact the platform administrator.</p>", ct);
        return RecoveryResult.Succeeded;
    }

    // A wrong recovery code counts against the account's lockout, which is the limit on guessing.
    private async Task<(User? User, long? CodeId)> MatchAsync(RecoverStartRequest request, RequestContext origin, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is not { IsActive: true, EmailConfirmed: true } || await users.IsLockedOutAsync(user)) return (null, null);

        var codeId = await backupCodes.FindAsync(user.Id, request.BackupCode, ct);
        if (codeId is null) await guard.RecordFailureAsync(user, origin, ct);
        return (user, codeId);
    }

    private async Task<bool> TakenAsync(User user, string newEmail)
    {
        var holder = await users.FindByEmailAsync(newEmail) ?? await users.FindByNameAsync(newEmail);
        return holder is not null && holder.Id != user.Id;
    }

    private async Task TrySendAsync(string recipient, string subject, string html, CancellationToken ct)
    {
        try
        {
            await email.SendEmailAsync(recipient, subject, html, ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Do not log the recipient or any code.
            logger.LogWarning("An account recovery email could not be delivered.");
        }
    }
}

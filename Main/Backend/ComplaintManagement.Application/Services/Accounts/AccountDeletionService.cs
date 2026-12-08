using System.Globalization;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services.Platform;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Application.Services.Accounts;

public sealed record AnonymizationRun(int Anonymized, int Skipped, int Failed);

/// <summary>
/// Account deletion. A request deactivates the account at once; the person has a grace period to cancel; after it
/// the person is anonymized. Complaints, messages, attachments, terms acceptances and audit records are kept.
/// </summary>
public interface IAccountDeletionService
{
    Task<AccountDeletionStatusResponse> StatusAsync(User user, CancellationToken ct);

    /// <summary>The caller has already confirmed the password.</summary>
    Task<ServiceResult> RequestAsync(RequestContext ctx, User user, CancellationToken ct);

    /// <summary>When a pending deletion can still be cancelled until; null when it cannot be.</summary>
    Task<DateTime?> CancellableUntilAsync(User user, CancellationToken ct);

    /// <summary>The caller has already confirmed the password. False when it is too late.</summary>
    Task<bool> CancelAsync(RequestContext ctx, User user, CancellationToken ct);

    /// <summary>Anonymizes every account whose grace period is over, except those held back.</summary>
    Task<AnonymizationRun> AnonymizeDueAsync(CancellationToken ct);

    string DateText(DateTime utc);
}

public sealed class AccountDeletionService(
    IApplicationDbContext db, IAccountSessions sessions, IAccountCodeService codes, IAccountAudit audit,
    IEmailService email, TimeProvider clock, IOptions<AccountDeletionOptions> options,
    IOptions<ReportingOptions> reporting, ILogger<AccountDeletionService> logger) : IAccountDeletionService
{
    public const string AnonymizedName = "Deleted user";
    private const int ListedReferences = 20;

    private int GraceDays => Math.Max(0, options.Value.GraceDays);

    public async Task<AccountDeletionStatusResponse> StatusAsync(User user, CancellationToken ct) =>
        new(GraceDays, await BlockersAsync(user.Id, await IsLastActiveAdminAsync(user.Id, ct), ct));

    public async Task<ServiceResult> RequestAsync(RequestContext ctx, User user, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (user.IsPlatformAccount) await LockPlatformAccountsAsync(ct);
        // Judged before the account is marked inactive, which would take it out of the list of administrators.
        var lastAdmin = await IsLastActiveAdminAsync(user.Id, ct);
        await LockOrganizationsAsync(user.Id, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        user.IsActive = false;
        user.DeletionRequestedAt = now;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        // Saved before the duties are read: it holds the account row until the end of the transaction, so an
        // assignment or ownership transfer to this person waits and then finds the account inactive.
        await db.SaveChangesAsync(ct);

        var blockers = await BlockersAsync(user.Id, lastAdmin, ct);
        if (blockers.Count > 0)
        {
            await transaction.RollbackAsync(ct);
            audit.Add(AccountAuditEventTypes.AccountDeletionRefused, user.Id, ctx, user.Id,
                details: string.Join(", ", blockers.Select(b => b.Code).Distinct()));
            await db.SaveChangesAsync(ct);
            return ServiceResults.Conflict(new
            {
                code = "deletion_blocked",
                message = "Hand over these duties before deleting your account.",
                blockers
            });
        }

        await sessions.RevokeAllAsync(user.Id, ct);
        await codes.DiscardAsync(user.Id, ct);
        audit.Add(AccountAuditEventTypes.AccountDeletionRequested, user.Id, ctx, user.Id);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        var cancelBy = now.AddDays(GraceDays);
        await NotifyAsync(user, "Your account is scheduled for deletion",
            $"Your account has been deactivated and will be deleted on {DateText(cancelBy)}. " +
            "To keep it, sign in with your password before then and choose to cancel the deletion. " +
            "If you did not ask for this, cancel it and change your password.");
        return ServiceResults.Ok(new AccountDeletionScheduledResponse(
            $"Your account is deactivated. You can cancel until {DateText(cancelBy)} by signing in.",
            DateTime.SpecifyKind(cancelBy, DateTimeKind.Utc)));
    }

    public async Task<DateTime?> CancellableUntilAsync(User user, CancellationToken ct)
    {
        if (user.DeletionRequestedAt is not { } requested || user.AnonymizedAt is not null) return null;
        var until = requested.AddDays(GraceDays);
        if (clock.GetUtcNow().UtcDateTime >= until) return null;
        // An administrator removed while the deletion was pending stays removed.
        if (user.IsPlatformAccount && !await PlatformRoles.IsAdminAsync(db, user.Id, ct)) return null;
        return DateTime.SpecifyKind(until, DateTimeKind.Utc);
    }

    public async Task<bool> CancelAsync(RequestContext ctx, User user, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (user.IsPlatformAccount) await LockPlatformAccountsAsync(ct);
        if (await CancellableUntilAsync(user, ct) is null) return false;

        user.IsActive = true;
        user.DeletionRequestedAt = null;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        audit.Add(AccountAuditEventTypes.AccountDeletionCancelled, user.Id, ctx, user.Id);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        await NotifyAsync(user, "Your account deletion was cancelled",
            "Your account is active again. If you did not do this, change your password.");
        return true;
    }

    public async Task<AnonymizationRun> AnonymizeDueAsync(CancellationToken ct)
    {
        var cutoff = clock.GetUtcNow().UtcDateTime.AddDays(-GraceDays);
        var due = await db.Users.AsNoTracking()
            .Where(u => u.DeletionRequestedAt != null && u.DeletionRequestedAt <= cutoff && u.AnonymizedAt == null)
            .OrderBy(u => u.DeletionRequestedAt).Select(u => u.Id).ToListAsync(ct);

        int anonymized = 0, skipped = 0, failed = 0;
        foreach (var id in due)
        {
            try
            {
                switch (await AnonymizeAsync(id, cutoff, ct))
                {
                    case true: anonymized++; break;
                    case false: skipped++; break;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One account that cannot be processed must not hold back the others; the next run tries again.
                failed++;
                logger.LogError(ex, "Account {UserId} could not be anonymized.", id);
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
        return new AnonymizationRun(anonymized, skipped, failed);
    }

    public string DateText(DateTime utc) => TimeZoneInfo
        .ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc),
            TimeZoneInfo.FindSystemTimeZoneById(reporting.Value.TimeZoneId))
        .ToString("d MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture);

    /// <summary>True when anonymized, false when held back, null when there was nothing to do any more.</summary>
    private async Task<bool?> AnonymizeAsync(int userId, DateTime cutoff, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockOrganizationsAsync(userId, ct);
        var user = await db.Users
            .FromSql($"SELECT * FROM [Users] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {userId}")
            .SingleOrDefaultAsync(ct);
        if (user is not { AnonymizedAt: null, DeletionRequestedAt: { } requested } || requested > cutoff) return null;

        var held = await HeldBackReasonAsync(user, ct);
        if (held is not null)
        {
            audit.Add(AccountAuditEventTypes.AccountAnonymizationSkipped, userId, null, details: held);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            logger.LogInformation("Anonymization of account {UserId} is on hold: {Reason}", userId, held);
            return false;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        await UnassignOpenComplaintsAsync(userId, now, ct);

        var replacement = $"deleted-{Guid.NewGuid():N}@deleted.invalid";
        var oldEmail = user.Email;
        var oldNormalized = user.NormalizedEmail;
        foreach (var membership in await db.OrganizationMemberships.Where(m => m.UserId == userId).ToListAsync(ct))
            membership.IsActive = false;
        if (oldNormalized is not null)
        {
            foreach (var invitation in await db.OrganizationInvitations
                .Where(i => i.NormalizedEmail == oldNormalized).ToListAsync(ct))
            {
                invitation.Email = replacement;
                invitation.NormalizedEmail = replacement.ToUpperInvariant();
                if (invitation.AcceptedAt is null) invitation.RevokedAt ??= now;
            }
        }
        if (oldEmail is not null)
            await db.OrganizationAuditEvents.Where(e => e.TargetEmail == oldEmail)
                .ExecuteUpdateAsync(set => set.SetProperty(e => e.TargetEmail, (string?)null), ct);

        // What only served the person's own use of the account.
        await db.RefreshTokens.Where(t => t.UserId == userId).ExecuteDeleteAsync(ct);
        await db.AccountCodes.Where(c => c.UserId == userId).ExecuteDeleteAsync(ct);
        await db.BackupCodes.Where(c => c.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserNotificationPreferences.Where(p => p.UserId == userId).ExecuteDeleteAsync(ct);
        await db.InAppNotifications.Where(n => n.RecipientUserId == userId).ExecuteDeleteAsync(ct);
        await db.NotificationOutboxMessages.Where(n => n.RecipientUserId == userId && n.SentAt == null)
            .ExecuteDeleteAsync(ct);
        var scope = $"user:{userId.ToString(CultureInfo.InvariantCulture)}";
        await db.IdempotencyRecords.Where(r => r.Scope == scope).ExecuteDeleteAsync(ct);
        await db.ChecklistProgress.Where(p => p.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserRoles.Where(r => r.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserClaims.Where(c => c.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserLogins.Where(l => l.UserId == userId).ExecuteDeleteAsync(ct);
        await db.UserTokens.Where(t => t.UserId == userId).ExecuteDeleteAsync(ct);

        user.FullName = AnonymizedName;
        user.Email = user.UserName = replacement;
        user.NormalizedEmail = user.NormalizedUserName = replacement.ToUpperInvariant();
        user.EmailConfirmed = false;
        user.PhoneNumber = null;
        user.PhoneNumberConfirmed = false;
        // The column cannot be empty of value; an empty hash matches no password.
        user.PasswordHash = string.Empty;
        user.SecurityStamp = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        user.ConcurrencyStamp = Guid.NewGuid().ToString();
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        user.IsActive = false;
        user.SuspendedAt = null;
        user.AnonymizedAt = now;
        audit.Add(AccountAuditEventTypes.AccountAnonymized, userId, null);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    private async Task<string?> HeldBackReasonAsync(User user, CancellationToken ct)
    {
        var suspended = await db.Organizations.AnyAsync(o => o.SuspendedAt != null &&
            (db.OrganizationMemberships.Any(m => m.OrganizationId == o.Id && m.UserId == user.Id) ||
             db.Complaints.Any(c => c.OrganizationId == o.Id && c.SubmittedByUserId == user.Id)), ct);
        if (suspended) return "An organization connected to this account is suspended.";
        if (user.IsPlatformAccount && await PlatformRoles.IsAdminAsync(db, user.Id, ct) &&
            !await PlatformAdminAccounts.Active(db).AnyAsync(u => u.Id != user.Id, ct))
            return "No other platform administrator is active.";
        return null;
    }

    // A complaint reopened during the grace period can come back to this person.
    private async Task UnassignOpenComplaintsAsync(int userId, DateTime now, CancellationToken ct)
    {
        foreach (var complaint in await OpenAssigned(userId).ToListAsync(ct))
        {
            complaint.AssignedToUserId = null;
            complaint.UpdatedAt = now;
            db.ComplaintAssignmentHistory.Add(new ComplaintAssignmentHistory
            {
                OrganizationId = complaint.OrganizationId, ComplaintId = complaint.Id,
                PreviousAssigneeUserId = userId, AssignedToUserId = null, AssignedByUserId = userId,
                Reason = "Account deleted.", OccurredAt = now
            });
        }
    }

    private IQueryable<Complaint> OpenAssigned(int userId) => db.Complaints.Where(c =>
        c.AssignedToUserId == userId &&
        (c.CurrentState == null ? c.ResolvedAt == null && c.ClosedAt == null : c.CurrentState.LifecycleStage == "Active"));

    private async Task<List<DeletionBlocker>> BlockersAsync(int userId, bool lastAdmin, CancellationToken ct)
    {
        var blockers = new List<DeletionBlocker>();
        if (lastAdmin)
            blockers.Add(new DeletionBlocker("last_platform_admin",
                "You are the only active platform administrator. Add another administrator first.", null, []));

        var owned = await db.OrganizationMemberships.AsNoTracking()
            .Where(m => m.UserId == userId && m.IsActive && m.Role == OrganizationRole.Owner &&
                (m.Organization.IsActive || m.Organization.SuspendedAt != null))
            .OrderBy(m => m.Organization.Name)
            .Select(m => new { m.Organization.Name, Suspended = m.Organization.SuspendedAt != null })
            .ToListAsync(ct);
        blockers.AddRange(owned.Select(o => new DeletionBlocker("organization_owner", o.Suspended
            ? $"You own {o.Name}, which is suspended. Ownership can be transferred after it is restored."
            : $"You own {o.Name}. Transfer ownership to another member first.", o.Name, [])));

        var assigned = await OpenAssigned(userId).AsNoTracking()
            .Where(c => c.Organization.IsActive || c.Organization.SuspendedAt != null)
            .OrderBy(c => c.SubmittedAt)
            .Select(c => new { c.OrganizationId, c.Organization.Name, c.PublicReference, c.Id })
            .ToListAsync(ct);
        foreach (var group in assigned.GroupBy(c => new { c.OrganizationId, c.Name }).OrderBy(g => g.Key.Name))
        {
            var count = group.Count();
            blockers.Add(new DeletionBlocker("open_complaints",
                count == 1
                    ? $"1 open complaint in {group.Key.Name} is assigned to you. Ask an administrator to reassign it."
                    : $"{count} open complaints in {group.Key.Name} are assigned to you. Ask an administrator to reassign them.",
                group.Key.Name,
                [.. group.Take(ListedReferences).Select(c => c.PublicReference ?? $"#{c.Id}")]));
        }
        return blockers;
    }

    private async Task<bool> IsLastActiveAdminAsync(int userId, CancellationToken ct) =>
        await PlatformAdminAccounts.Active(db).AnyAsync(u => u.Id == userId, ct) &&
        !await PlatformAdminAccounts.Active(db).AnyAsync(u => u.Id != userId, ct);

    // The same lock the platform administration uses, so two administrators cannot leave none between them.
    private Task LockPlatformAccountsAsync(CancellationToken ct) =>
        db.Users.FromSql($"SELECT * FROM [Users] WITH (UPDLOCK, HOLDLOCK) WHERE [IsPlatformAccount] = 1")
            .AsNoTracking().Select(u => u.Id).ToListAsync(ct);

    // Always in the same order, so two of these cannot wait on each other.
    private async Task LockOrganizationsAsync(int userId, CancellationToken ct)
    {
        var ids = await db.Organizations.AsNoTracking()
            .Where(o => db.OrganizationMemberships.Any(m => m.OrganizationId == o.Id && m.UserId == userId) ||
                db.Complaints.Any(c => c.OrganizationId == o.Id && c.SubmittedByUserId == userId))
            .OrderBy(o => o.Id).Select(o => o.Id).ToListAsync(ct);
        foreach (var id in ids) await db.LockOrganizationAsync(id, ct);
    }

    // The change has already happened; a mail server that is down must not turn it into an error.
    private async Task NotifyAsync(User user, string subject, string text)
    {
        try
        {
            await email.SendEmailAsync(user.Email!, subject,
                $"<p>{HtmlEncoder.Default.Encode(text)}</p>", CancellationToken.None);
        }
        catch (Exception)
        {
            logger.LogWarning("An account deletion email could not be sent to account {UserId}.", user.Id);
        }
    }
}

using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace ComplaintManagement.Application.Services.Accounts;

public static class AccountAuditEventTypes
{
    public const string SignInSucceeded = "SignInSucceeded";
    public const string SignInFailed = "SignInFailed";
    public const string AccountLockedOut = "AccountLockedOut";
    public const string SignedOut = "SignedOut";
    public const string PasswordChanged = "PasswordChanged";
    public const string PasswordResetRequested = "PasswordResetRequested";
    public const string PasswordReset = "PasswordReset";
    public const string SessionReuseDetected = "SessionReuseDetected";
    public const string BackupCodesCreated = "BackupCodesCreated";
    public const string AccountRecovered = "AccountRecovered";
    public const string AdminPasswordResetSent = "AdminPasswordResetSent";
    public const string AccountUnlocked = "AccountUnlocked";
    public const string AccountSuspended = "AccountSuspended";
    public const string AccountRestored = "AccountRestored";
    public const string OrganizationSuspended = "OrganizationSuspended";
    public const string OrganizationRestored = "OrganizationRestored";
    public const string PlatformAdminCreated = "PlatformAdminCreated";
    public const string PlatformAdminAdded = "PlatformAdminAdded";
    public const string PlatformAdminRemoved = "PlatformAdminRemoved";
    public const string AccountDeletionRequested = "AccountDeletionRequested";
    public const string AccountDeletionRefused = "AccountDeletionRefused";
    public const string AccountDeletionCancelled = "AccountDeletionCancelled";
    public const string AccountAnonymized = "AccountAnonymized";
    public const string AccountAnonymizationSkipped = "AccountAnonymizationSkipped";
}

public interface IAccountAudit
{
    /// <summary>Records who did what, when and from where, and saves it.</summary>
    Task RecordAsync(string eventType, int? userId, string? ipAddress, string correlationId, CancellationToken ct);

    /// <summary>Adds a record that is saved together with the change it describes.</summary>
    void Add(string eventType, int? userId, RequestContext? origin, int? actorUserId = null,
        int? organizationId = null, string? reason = null, string? details = null);
}

public sealed class AccountAudit(IApplicationDbContext db, TimeProvider clock, ILogger<AccountAudit> logger) : IAccountAudit
{
    public async Task RecordAsync(
        string eventType, int? userId, string? ipAddress, string correlationId, CancellationToken ct)
    {
        if (eventType == AccountAuditEventTypes.AccountLockedOut)
            logger.LogWarning("Account {UserId} was locked after repeated failed sign-ins.", userId);

        db.AccountAuditEvents.Add(new AccountAuditEvent
        {
            EventType = eventType,
            UserId = userId,
            IpAddress = ipAddress,
            CorrelationId = correlationId,
            OccurredAt = clock.GetUtcNow().UtcDateTime
        });
        await db.SaveChangesAsync(ct);
    }

    public void Add(string eventType, int? userId, RequestContext? origin, int? actorUserId = null,
        int? organizationId = null, string? reason = null, string? details = null) =>
        db.AccountAuditEvents.Add(new AccountAuditEvent
        {
            EventType = eventType,
            UserId = userId,
            ActorUserId = actorUserId,
            OrganizationId = organizationId,
            Reason = reason,
            Details = details,
            IpAddress = origin?.IpAddress,
            CorrelationId = origin?.CorrelationId,
            OccurredAt = clock.GetUtcNow().UtcDateTime
        });
}

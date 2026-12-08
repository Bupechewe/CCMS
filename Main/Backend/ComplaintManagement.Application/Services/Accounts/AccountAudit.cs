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
}

public interface IAccountAudit
{
    /// <summary>Records who did what, when and from where.</summary>
    Task RecordAsync(string eventType, int? userId, string? ipAddress, string correlationId, CancellationToken ct);
}

public sealed class AccountAudit(IApplicationDbContext db, ILogger<AccountAudit> logger) : IAccountAudit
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
            OccurredAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
    }
}

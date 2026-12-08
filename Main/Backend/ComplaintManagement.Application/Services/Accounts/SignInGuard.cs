using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace ComplaintManagement.Application.Services.Accounts;

public interface ISignInGuard
{
    /// <summary>Counts a wrong password or code against the account's lockout, and records a new lock.</summary>
    Task RecordFailureAsync(User user, RequestContext origin, CancellationToken ct);
}

public sealed class SignInGuard(
    UserManager<User> users, IAccountAudit audit, IApplicationDbContext db, ILogger<SignInGuard> logger) : ISignInGuard
{
    public async Task RecordFailureAsync(User user, RequestContext origin, CancellationToken ct)
    {
        if (await users.IsLockedOutAsync(user)) return;
        await users.AccessFailedAsync(user);
        if (!await users.IsLockedOutAsync(user)) return;

        logger.LogWarning("Account {UserId} was locked after repeated failed attempts.", user.Id);
        audit.Add(AccountAuditEventTypes.AccountLockedOut, user.Id, origin);
        await db.SaveChangesAsync(ct);
    }
}

using ComplaintManagement.Application.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Accounts;

public static class AccountAuditRetention
{
    /// <summary>Deletes account audit records older than the retention period and returns how many.</summary>
    public static async Task<int> DeleteExpiredAsync(
        IApplicationDbContext db, DateTime now, int retentionDays, CancellationToken ct)
    {
        if (retentionDays <= 0) return 0;
        var cutoff = now.AddDays(-retentionDays);
        return await db.AccountAuditEvents.Where(e => e.OccurredAt < cutoff).ExecuteDeleteAsync(ct);
    }
}

using ComplaintManagement.Application.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Accounts;

public static class AccountCleanup
{
    /// <summary>
    /// Deletes expired codes, and session families in which nothing can be used any more. A family that is
    /// still alive keeps its used tokens, so that a copied one is still recognised.
    /// </summary>
    public static async Task<(int Sessions, int Codes)> DeleteExpiredAsync(
        IApplicationDbContext db, DateTime now, CancellationToken ct)
    {
        var sessions = await db.RefreshTokens
            .Where(t => !db.RefreshTokens.Any(other => other.FamilyId == t.FamilyId && other.ExpiresAt > now))
            .ExecuteDeleteAsync(ct);
        var codes = await db.AccountCodes.Where(c => c.ExpiresAt <= now).ExecuteDeleteAsync(ct);
        return (sessions, codes);
    }
}

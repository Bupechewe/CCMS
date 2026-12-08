using System.Globalization;
using System.Security.Cryptography;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Accounts;

public static class AccountCodePurposes
{
    public const string PasswordReset = "PasswordReset";
    public const string RecoveryEmail = "RecoveryEmail";
}

public interface IAccountCodeService
{
    /// <summary>A new code to email, replacing any earlier one; null while the resend wait is running.</summary>
    Task<string?> IssueAsync(int userId, string purpose, string? boundTo, CancellationToken ct);

    /// <summary>True once, for the right code within its lifetime and its limit of tries.</summary>
    Task<bool> RedeemAsync(int userId, string purpose, string code, string? boundTo, CancellationToken ct);

    Task DiscardAsync(int userId, CancellationToken ct);
}

public sealed class AccountCodeService(IApplicationDbContext db, SecretHasher hasher, TimeProvider clock) : IAccountCodeService
{
    public async Task<string?> IssueAsync(int userId, string purpose, string? boundTo, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var current = await db.AccountCodes.AsNoTracking()
            .SingleOrDefaultAsync(c => c.UserId == userId && c.Purpose == purpose, ct);
        if (current is not null && now - current.SentAt < AccountSecurityRules.CodeResendWait)
            return null;

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000)
            .ToString("D" + AccountSecurityRules.CodeLength, CultureInfo.InvariantCulture);
        var hash = hasher.Hash(Material(userId, purpose, boundTo, code));
        var expires = now + AccountSecurityRules.CodeLifetime;

        if (current is not null)
        {
            // Only one of two parallel requests replaces the row, so only one email goes out.
            var replaced = await db.AccountCodes
                .Where(c => c.Id == current.Id && c.SentAt == current.SentAt)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(c => c.CodeHash, hash)
                    .SetProperty(c => c.SentAt, now)
                    .SetProperty(c => c.ExpiresAt, expires)
                    .SetProperty(c => c.FailedAttempts, 0), ct);
            return replaced == 1 ? code : null;
        }

        var row = new AccountCode
        {
            UserId = userId, Purpose = purpose, CodeHash = hash, SentAt = now, ExpiresAt = expires
        };
        db.AccountCodes.Add(row);
        try
        {
            await db.SaveChangesAsync(ct);
            return code;
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            db.Entry(row).State = EntityState.Detached;
            return null;
        }
    }

    public async Task<bool> RedeemAsync(int userId, string purpose, string code, string? boundTo, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        // The try is counted before the code is compared, so parallel guesses cannot exceed the limit.
        var counted = await db.AccountCodes
            .Where(c => c.UserId == userId && c.Purpose == purpose && c.ExpiresAt > now &&
                c.FailedAttempts < AccountSecurityRules.CodeAttempts)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.FailedAttempts, c => c.FailedAttempts + 1), ct);
        if (counted != 1) return false;

        var row = await db.AccountCodes.AsNoTracking()
            .SingleOrDefaultAsync(c => c.UserId == userId && c.Purpose == purpose, ct);
        if (row is null || !hasher.Matches(Material(userId, purpose, boundTo, code), row.CodeHash)) return false;

        return await db.AccountCodes.Where(c => c.Id == row.Id && c.CodeHash == row.CodeHash)
            .ExecuteDeleteAsync(ct) == 1;
    }

    public Task DiscardAsync(int userId, CancellationToken ct) =>
        db.AccountCodes.Where(c => c.UserId == userId).ExecuteDeleteAsync(ct);

    private static string Material(int userId, string purpose, string? boundTo, string code) =>
        $"{purpose}|{userId}|{boundTo?.ToUpperInvariant()}|{code.Trim()}";
}

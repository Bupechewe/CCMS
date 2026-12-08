using System.Security.Cryptography;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Accounts;

public sealed record BackupCodeStatus(int Remaining, DateTime? CreatedAt);

public interface IBackupCodeService
{
    /// <summary>A new set of codes that voids any earlier set. This is the only time they can be read.</summary>
    Task<string[]> CreateAsync(int userId, RequestContext origin, CancellationToken ct);

    Task<BackupCodeStatus> StatusAsync(int userId, CancellationToken ct);

    /// <summary>The id of the unused code that matches, without using it up.</summary>
    Task<long?> FindAsync(int userId, string code, CancellationToken ct);

    /// <summary>Uses the code up; true only for the first caller.</summary>
    Task<bool> ConsumeAsync(long id, CancellationToken ct);
}

public sealed class BackupCodeService(
    IApplicationDbContext db, SecretHasher hasher, TimeProvider clock, IAccountAudit audit) : IBackupCodeService
{
    // Thirty-two characters, without the pairs that are easily confused: no I or O, no 0 or 1.
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int GroupLength = 5;

    public async Task<string[]> CreateAsync(int userId, RequestContext origin, CancellationToken ct)
    {
        var codes = new HashSet<string>(StringComparer.Ordinal);
        while (codes.Count < AccountSecurityRules.BackupCodeCount)
            codes.Add($"{Group()}-{Group()}");

        var now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.BackupCodes.Where(c => c.UserId == userId).ExecuteDeleteAsync(ct);
        db.BackupCodes.AddRange(codes.Select(code => new BackupCode
        {
            UserId = userId, CodeHash = hasher.Hash(Material(userId, code)), CreatedAt = now
        }));
        audit.Add(AccountAuditEventTypes.BackupCodesCreated, userId, origin);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return [.. codes];
    }

    public async Task<BackupCodeStatus> StatusAsync(int userId, CancellationToken ct)
    {
        var remaining = await db.BackupCodes.CountAsync(c => c.UserId == userId && c.UsedAt == null, ct);
        var created = await db.BackupCodes.Where(c => c.UserId == userId)
            .Select(c => (DateTime?)c.CreatedAt).FirstOrDefaultAsync(ct);
        return new BackupCodeStatus(remaining, created is { } value ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : null);
    }

    public async Task<long?> FindAsync(int userId, string code, CancellationToken ct)
    {
        var hashes = hasher.Candidates(Material(userId, code));
        return await db.BackupCodes.Where(c => c.UserId == userId && c.UsedAt == null && hashes.Contains(c.CodeHash))
            .Select(c => (long?)c.Id).FirstOrDefaultAsync(ct);
    }

    public async Task<bool> ConsumeAsync(long id, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return await db.BackupCodes.Where(c => c.Id == id && c.UsedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.UsedAt, now), ct) == 1;
    }

    private static string Group() => RandomNumberGenerator.GetString(Alphabet, GroupLength);

    // Typed with or without the hyphen, in either case.
    private static string Material(int userId, string code) =>
        $"backup|{userId}|{string.Concat(code.Where(char.IsLetterOrDigit)).ToUpperInvariant()}";
}

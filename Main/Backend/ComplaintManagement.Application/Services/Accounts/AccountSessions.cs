using System.Buffers.Text;
using System.Security.Cryptography;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Application.Services.Accounts;

/// <summary>A refresh token to put in the browser's cookie. The raw value exists only here.</summary>
public sealed record IssuedRefreshToken(User User, string Token, Guid FamilyId, DateTime ExpiresAt);

public interface IAccountSessions
{
    /// <summary>Starts a new family of refresh tokens for a sign-in.</summary>
    Task<IssuedRefreshToken> StartAsync(User user, CancellationToken ct);

    /// <summary>
    /// Exchanges a refresh token for the next one; null when the session has ended. A token that was already
    /// exchanged ends its whole family, because two holders means one of them copied it.
    /// </summary>
    Task<IssuedRefreshToken?> RefreshAsync(string token, RequestContext origin, CancellationToken ct);

    Task<bool> IsRevokedAsync(Guid familyId, CancellationToken ct);

    /// <summary>Revokes every refresh token of the account. Access tokens end when the security stamp changes.</summary>
    Task RevokeAllAsync(int userId, CancellationToken ct);
}

public sealed class AccountSessions(
    IApplicationDbContext db, SecretHasher hasher, TimeProvider clock, IOptions<SignInSessionOptions> options,
    IAccountAudit audit, ILogger<AccountSessions> logger) : IAccountSessions
{
    private const string HashPurpose = "refresh|";

    public async Task<IssuedRefreshToken> StartAsync(User user, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return await AddAsync(user, Guid.NewGuid(), now, now.AddDays(options.Value.AbsoluteDays), ct);
    }

    public async Task<IssuedRefreshToken?> RefreshAsync(string token, RequestContext origin, CancellationToken ct)
    {
        if (token.Length is 0 or > 100) return null;
        var hashes = hasher.Candidates(HashPurpose + token);
        var row = await db.RefreshTokens.AsNoTracking().SingleOrDefaultAsync(t => hashes.Contains(t.TokenHash), ct);
        if (row is null || await IsRevokedAsync(row.FamilyId, ct)) return null;
        if (row.UsedAt is not null) return await EndReusedFamilyAsync(row, origin, ct);

        var now = clock.GetUtcNow().UtcDateTime;
        if (row.ExpiresAt <= now || row.FamilyExpiresAt <= now) return null;

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == row.UserId, ct);
        if (user is not { IsActive: true, EmailConfirmed: true, SecurityStamp: { } stamp } ||
            SessionVersion.From(stamp) != row.SessionVersion)
            return null;

        // Of two requests with the same token only one marks it used.
        var claimed = await db.RefreshTokens
            .Where(t => t.Id == row.Id && t.UsedAt == null && t.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.UsedAt, now), ct);
        if (claimed != 1)
            return await db.RefreshTokens.AnyAsync(t => t.Id == row.Id && t.UsedAt != null, ct)
                ? await EndReusedFamilyAsync(row, origin, ct)
                : null;

        return await AddAsync(user, row.FamilyId, now, row.FamilyExpiresAt, ct);
    }

    // One revoked token marks the whole family, so a token added while it was being revoked is dead too.
    public Task<bool> IsRevokedAsync(Guid familyId, CancellationToken ct) =>
        db.RefreshTokens.AnyAsync(t => t.FamilyId == familyId && t.RevokedAt != null, ct);

    public Task RevokeAllAsync(int userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.RevokedAt, now), ct);
    }

    private async Task<IssuedRefreshToken?> EndReusedFamilyAsync(RefreshToken row, RequestContext origin, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await db.RefreshTokens.Where(t => t.FamilyId == row.FamilyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.RevokedAt, now), ct);
        logger.LogWarning("A used refresh token was presented again for account {UserId}; that session was ended.", row.UserId);
        audit.Add(AccountAuditEventTypes.SessionReuseDetected, row.UserId, origin);
        await db.SaveChangesAsync(ct);
        return null;
    }

    private async Task<IssuedRefreshToken> AddAsync(
        User user, Guid familyId, DateTime now, DateTime familyExpiresAt, CancellationToken ct)
    {
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var sliding = now.AddDays(options.Value.RefreshTokenDays);
        var row = new RefreshToken
        {
            UserId = user.Id,
            FamilyId = familyId,
            TokenHash = hasher.Hash(HashPurpose + token),
            SessionVersion = SessionVersion.From(user.SecurityStamp!),
            CreatedAt = now,
            ExpiresAt = sliding < familyExpiresAt ? sliding : familyExpiresAt,
            FamilyExpiresAt = familyExpiresAt
        };
        db.RefreshTokens.Add(row);
        await db.SaveChangesAsync(ct);
        return new IssuedRefreshToken(user, token, familyId, row.ExpiresAt);
    }
}

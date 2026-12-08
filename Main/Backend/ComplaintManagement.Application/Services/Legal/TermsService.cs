using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Legal;

/// <summary>
/// Which terms an account still has to accept: the platform's, and the own terms of each organization it
/// belongs to. A version is asked for at the first sign-in after it was published; sessions that were already
/// signed in are not interrupted.
/// </summary>
public interface ITermsService
{
    Task<LegalDocumentResponse[]> PendingAsync(int userId, DateTime signedInAt, CancellationToken ct);

    /// <summary>Records the acceptance of the named wordings. Conflict when one of them is no longer current.</summary>
    Task<ServiceResult> AcceptAsync(int userId, string[]? versionKeys, CancellationToken ct);

    /// <summary>The acceptance made with registration.</summary>
    Task RecordPlatformAsync(int userId, CancellationToken ct);
}

public sealed class TermsService(IApplicationDbContext db, TimeProvider clock) : ITermsService
{
    private sealed record Required(int? OrganizationId, string? OrganizationName, int LatestVersion);

    public async Task<LegalDocumentResponse[]> PendingAsync(int userId, DateTime signedInAt, CancellationToken ct)
    {
        var documents = new List<LegalDocumentResponse>();
        foreach (var required in await RequiredAsync(userId, signedInAt, ct))
            documents.Add(required.OrganizationId is int organizationId
                ? await LegalService.CurrentAsync(db, organizationId, required.OrganizationName!, LegalKinds.Terms, ct)
                : LegalService.Platform(LegalKinds.Terms));
        return [.. documents];
    }

    public async Task<ServiceResult> AcceptAsync(int userId, string[]? versionKeys, CancellationToken ct)
    {
        if (versionKeys is not { Length: > 0 and <= 50 })
            return ServiceResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["versionKeys"] = ["Say which terms you accept."]
            });

        // Everything that is pending as of now, so that a stale page cannot accept a wording it did not show.
        var pending = await RequiredAsync(userId, clock.GetUtcNow().UtcDateTime, ct);
        var current = pending.ToDictionary(r => r.OrganizationId is int id
            ? LegalService.OrganizationVersionKey(id, r.LatestVersion)
            : LegalService.PlatformVersionKey(r.LatestVersion), StringComparer.Ordinal);
        foreach (var key in versionKeys.Distinct(StringComparer.Ordinal))
        {
            if (current.TryGetValue(key, out var required))
                await AddAsync(userId, required.OrganizationId, required.LatestVersion, ct);
            // Repeating an acceptance that is already recorded is harmless.
            else if (!await IsRecordedAsync(userId, key, ct))
                return ServiceResults.Conflict(new
                {
                    code = "terms_changed",
                    message = "The terms were updated while you were reading. Review the new version."
                });
        }

        return ServiceResults.NoContent();
    }

    public Task RecordPlatformAsync(int userId, CancellationToken ct) =>
        AddAsync(userId, null, PlatformLegalText.TermsVersion, ct);

    private async Task<List<Required>> RequiredAsync(int userId, DateTime signedInAt, CancellationToken ct)
    {
        var accepted = await db.TermsAcceptances.AsNoTracking().Where(a => a.UserId == userId)
            .GroupBy(a => a.OrganizationId)
            .Select(g => new { OrganizationId = g.Key, Version = g.Max(a => a.Version) })
            .ToListAsync(ct);
        int AcceptedVersion(int? organizationId) =>
            accepted.FirstOrDefault(a => a.OrganizationId == organizationId)?.Version ?? 0;

        var required = new List<Required>();
        if (PlatformLegalText.TermsPublishedAt <= signedInAt && AcceptedVersion(null) < PlatformLegalText.TermsVersion)
            required.Add(new Required(null, null, PlatformLegalText.TermsVersion));

        var organizations = await (
            from m in db.OrganizationMemberships.AsNoTracking()
            where m.UserId == userId && m.IsActive && m.Organization.IsActive
            from d in db.LegalDocuments.Where(d => d.OrganizationId == m.OrganizationId && d.Kind == LegalKinds.Terms)
            group new { d.Version, d.ConfirmedAt } by new { m.OrganizationId, m.Organization.Name } into g
            select new
            {
                g.Key.OrganizationId, g.Key.Name,
                Latest = g.Max(x => x.Version),
                // The newest version that existed when the person signed in.
                AtSignIn = g.Max(x => x.ConfirmedAt <= signedInAt ? x.Version : 0)
            }).ToListAsync(ct);
        required.AddRange(organizations.Where(o => AcceptedVersion(o.OrganizationId) < o.AtSignIn)
            .OrderBy(o => o.Name).Select(o => new Required(o.OrganizationId, o.Name, o.Latest)));
        return required;
    }

    private Task<bool> IsRecordedAsync(int userId, string key, CancellationToken ct)
    {
        var parts = key.Split(':');
        if (parts is ["platform", var platform] && int.TryParse(platform, out var platformVersion))
            return db.TermsAcceptances.AnyAsync(a =>
                a.UserId == userId && a.OrganizationId == null && a.Version == platformVersion, ct);
        if (parts is ["org", var organization, var version] &&
            int.TryParse(organization, out var organizationId) && int.TryParse(version, out var number))
            return db.TermsAcceptances.AnyAsync(a =>
                a.UserId == userId && a.OrganizationId == organizationId && a.Version == number, ct);
        return Task.FromResult(false);
    }

    private async Task AddAsync(int userId, int? organizationId, int version, CancellationToken ct)
    {
        if (await db.TermsAcceptances.AnyAsync(a =>
                a.UserId == userId && a.OrganizationId == organizationId && a.Version == version, ct))
            return;

        var acceptance = new TermsAcceptance
        {
            UserId = userId, OrganizationId = organizationId, Version = version,
            AcceptedAt = clock.GetUtcNow().UtcDateTime
        };
        db.TermsAcceptances.Add(acceptance);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // A second click recorded it first.
            db.Entry(acceptance).State = EntityState.Detached;
        }
    }
}

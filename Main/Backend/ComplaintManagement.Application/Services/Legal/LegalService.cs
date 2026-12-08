using System.Globalization;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.Legal;

public interface ILegalService
{
    Task<ServiceResult> GetPlatformAsync(string kind, CancellationToken ct);
    Task<ServiceResult> GetForOrganizationAsync(string slug, string kind, CancellationToken ct);
    Task<ServiceResult> GetSettingsAsync(RequestContext ctx, int organizationId, CancellationToken ct);
    Task<ServiceResult> PublishAsync(RequestContext ctx, int organizationId, string kind, PublishLegalTextRequest request, CancellationToken ct);
}

public sealed class LegalService(IApplicationDbContext db, TimeProvider clock) : ILegalService
{
    public const int MinimumBodyLength = 50;
    public const int MaximumBodyLength = 40_000;

    public Task<ServiceResult> GetPlatformAsync(string kind, CancellationToken ct) =>
        Task.FromResult(LegalKinds.IsKnown(kind) ? ServiceResults.Ok(Platform(kind)) : ServiceResults.NotFound());

    public async Task<ServiceResult> GetForOrganizationAsync(string slug, string kind, CancellationToken ct)
    {
        if (!LegalKinds.IsKnown(kind)) return ServiceResults.NotFound();
        // A suspended organization's wording stays readable: complainants can still look at their complaints.
        var organization = await db.Organizations.AsNoTracking()
            .Where(o => o.Slug == slug.ToLowerInvariant() && (o.IsActive || o.SuspendedAt != null))
            .Select(o => new { o.Id, o.Name }).SingleOrDefaultAsync(ct);
        return organization is null
            ? ServiceResults.NotFound()
            : ServiceResults.Ok(await CurrentAsync(db, organization.Id, organization.Name, kind, ct));
    }

    public async Task<ServiceResult> GetSettingsAsync(RequestContext ctx, int organizationId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        if (!await CanManageAsync(organizationId, userId, ct)) return ServiceResults.Forbid();

        var name = await db.Organizations.Where(o => o.Id == organizationId).Select(o => o.Name).SingleAsync(ct);
        var history = await (
            from d in db.LegalDocuments.AsNoTracking()
            join u in db.Users on d.ConfirmedByUserId equals u.Id
            where d.OrganizationId == organizationId
            orderby d.ConfirmedAt descending, d.Id descending
            select new { d.Kind, d.Version, d.ConfirmedAt, u.FullName }).ToListAsync(ct);
        ctx.NoStore();
        return ServiceResults.Ok(new LegalSettingsResponse(
            await CurrentAsync(db, organizationId, name, LegalKinds.Privacy, ct),
            await CurrentAsync(db, organizationId, name, LegalKinds.Terms, ct),
            history.Select(h => new LegalHistoryItem(h.Kind, h.Version, Utc(h.ConfirmedAt), h.FullName)).ToArray()));
    }

    public async Task<ServiceResult> PublishAsync(
        RequestContext ctx, int organizationId, string kind, PublishLegalTextRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        if (!LegalKinds.IsKnown(kind)) return ServiceResults.NotFound();
        if (!await CanManageAsync(organizationId, userId, ct)) return ServiceResults.Forbid();

        var body = request.Body?.Replace("\r\n", "\n").Trim() ?? string.Empty;
        var errors = new Dictionary<string, string[]>();
        if (body.Length is < MinimumBodyLength or > MaximumBodyLength)
            errors["body"] = [$"Write between {MinimumBodyLength} and {MaximumBodyLength} characters."];
        if (!request.Confirmed)
            errors["confirmed"] = ["Confirm that this is your organization's wording."];
        if (errors.Count > 0) return ServiceResults.ValidationProblem(errors);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is not { IsActive: true }) return ServiceResults.NotFound();
        var latest = await db.LegalDocuments.Where(d => d.OrganizationId == organizationId && d.Kind == kind)
            .MaxAsync(d => (int?)d.Version, ct) ?? 0;
        if (request.BasedOnVersion != latest)
            return ServiceResults.Conflict(new
            {
                code = "legal_text_changed",
                message = "Someone else published a newer version. Reload to see it before publishing yours."
            });

        var now = clock.GetUtcNow().UtcDateTime;
        db.LegalDocuments.Add(new LegalDocument
        {
            OrganizationId = organizationId, Kind = kind, Version = latest + 1, Body = body,
            ConfirmedAt = now, ConfirmedByUserId = userId
        });
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId, ActorUserId = userId, EventType = "LegalTextPublished",
            Details = $"{kind} version {latest + 1}", OccurredAt = now
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResults.Created($"/api/organizations/{organizationId}/legal",
            await CurrentAsync(db, organizationId, organization.Name, kind, ct));
    }

    /// <summary>The organization's latest published wording, or the platform draft when it has none.</summary>
    public static async Task<LegalDocumentResponse> CurrentAsync(
        IApplicationDbContext db, int organizationId, string organizationName, string kind, CancellationToken ct)
    {
        var own = await db.LegalDocuments.AsNoTracking()
            .Where(d => d.OrganizationId == organizationId && d.Kind == kind)
            .OrderByDescending(d => d.Version).FirstOrDefaultAsync(ct);
        return own is null
            ? Platform(kind) with { OrganizationName = organizationName }
            : new LegalDocumentResponse(kind, OrganizationVersionKey(organizationId, own.Version), own.Version,
                own.Body, false, Utc(own.ConfirmedAt), organizationName, PlatformLegalText.SuspensionRetentionNotice);
    }

    public static LegalDocumentResponse Platform(string kind)
    {
        var terms = kind == LegalKinds.Terms;
        var version = terms ? PlatformLegalText.TermsVersion : PlatformLegalText.PrivacyVersion;
        return new LegalDocumentResponse(kind, PlatformVersionKey(version), version,
            terms ? PlatformLegalText.Terms : PlatformLegalText.Privacy, true, null, null,
            PlatformLegalText.SuspensionRetentionNotice);
    }

    /// <summary>Names one exact wording, so an acceptance says which text was seen.</summary>
    public static string PlatformVersionKey(int version) =>
        string.Create(CultureInfo.InvariantCulture, $"platform:{version}");

    public static string OrganizationVersionKey(int organizationId, int version) =>
        string.Create(CultureInfo.InvariantCulture, $"org:{organizationId}:{version}");

    private Task<bool> CanManageAsync(int organizationId, int userId, CancellationToken ct) =>
        OrganizationAccess.HasPermissionAsync(db, organizationId, userId, OrganizationPermission.ManageOrganization, ct);

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
}

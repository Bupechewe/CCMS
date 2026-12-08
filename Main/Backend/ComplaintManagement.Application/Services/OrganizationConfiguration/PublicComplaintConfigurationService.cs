using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using Microsoft.EntityFrameworkCore;
using ComplaintManagement.Application.Services.Legal;
using System.Security.Claims;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.OrganizationConfiguration;

public interface IPublicComplaintConfigurationService
{
    Task<ServiceResult> GetPublicOrganizationsSubmissionOptions(RequestContext ctx, string slug, CancellationToken ct);
    Task<ServiceResult> GetCategoriesAsync(RequestContext ctx, string slug, int? page, int? pageSize, CancellationToken ct);
    Task<ServiceResult> GetDepartmentsAsync(RequestContext ctx, string slug, int? page, int? pageSize, CancellationToken ct);
}

public sealed class PublicComplaintConfigurationService(IApplicationDbContext db) : IPublicComplaintConfigurationService
{
    public async Task<ServiceResult> GetPublicOrganizationsSubmissionOptions(RequestContext ctx, string slug, CancellationToken ct)
    {
        var options = await db.Organizations.AsNoTracking()
            .Where(o => o.Slug == slug.ToLowerInvariant() && o.IsActive &&
                (o.AllowRegisteredSubmissions || o.AllowGuestSubmissions || o.AllowAnonymousSubmissions))
            .Select(o => new
            {
                o.Id, o.Name, o.Description, o.Website, o.PublicContactEmail,
                o.AllowRegisteredSubmissions, o.AllowGuestSubmissions,
                o.AllowAnonymousSubmissions, o.AnonymousRetentionDays
            })
            .SingleOrDefaultAsync(ct);
        if (options is null) return ServiceResults.NotFound();
        var terms = await LegalService.CurrentAsync(db, options.Id, options.Name, LegalKinds.Terms, ct);
        return ServiceResults.Ok(new
        {
            options.Name, options.Description, options.Website, options.PublicContactEmail,
            options.AllowRegisteredSubmissions, options.AllowGuestSubmissions,
            options.AllowAnonymousSubmissions, options.AnonymousRetentionDays, TermsVersion = terms.VersionKey
        });
    }

    public async Task<ServiceResult> GetCategoriesAsync(RequestContext ctx, string slug, int? page, int? pageSize, CancellationToken ct)
    {
        var error = ValidatePage(
            page, pageSize, out var requestedPage, out var requestedPageSize);

        if (error is not null)
            return error;

        var organizationId = await GetOrganizationIdAsync(slug, db, ct);

        if (organizationId is null)
            return ServiceResults.NotFound();

        var query = db.ComplaintCategories
            .AsNoTracking()
            .Where(c => c.OrganizationId == organizationId.Value && c.IsActive);

        var totalCount = await query.CountAsync(ct);

        var items = await query
            .OrderBy(c => c.Name)
            .ThenBy(c => c.Id)
            .Skip((requestedPage - 1) * requestedPageSize)
            .Take(requestedPageSize)
            .Select(c => new
            {
                c.Id,
                c.Name,
                c.Code,
                c.Description
            })
            .ToListAsync(ct);

        return ServiceResults.Ok(new
        {
            page = requestedPage,
            pageSize = requestedPageSize,
            totalCount,
            items
        });
    }

    public async Task<ServiceResult> GetDepartmentsAsync(RequestContext ctx, string slug, int? page, int? pageSize, CancellationToken ct)
    {
        var error = ValidatePage(
            page, pageSize, out var requestedPage, out var requestedPageSize);

        if (error is not null)
            return error;

        var organizationId = await GetOrganizationIdAsync(slug, db, ct);

        if (organizationId is null)
            return ServiceResults.NotFound();

        var query = db.OrganizationDepartments
            .AsNoTracking()
            .Where(d => d.OrganizationId == organizationId.Value && d.IsActive);

        var totalCount = await query.CountAsync(ct);

        var items = await query
            .OrderBy(d => d.Name)
            .ThenBy(d => d.Id)
            .Skip((requestedPage - 1) * requestedPageSize)
            .Take(requestedPageSize)
            .Select(d => new
            {
                d.Id,
                d.Name,
                d.Code,
                d.Description
            })
            .ToListAsync(ct);

        return ServiceResults.Ok(new
        {
            page = requestedPage,
            pageSize = requestedPageSize,
            totalCount,
            items
        });
    }

    private static ServiceResult? ValidatePage(
        int? page,
        int? pageSize,
        out int requestedPage,
        out int requestedPageSize)
    {
        requestedPage = page ?? 1;
        requestedPageSize = pageSize ?? 50;

        if (requestedPage < 1 || requestedPage > 1_000_000 ||
            requestedPageSize < 1 || requestedPageSize > 100)
        {
            return ServiceResults.BadRequest(new
            {
                message = "Page must be between 1 and 1000000, and pageSize between 1 and 100."
            });
        }

        return null;
    }

    private static async Task<int?> GetOrganizationIdAsync(
        string slug,
        IApplicationDbContext db,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(slug))
            return null;

        return await db.Organizations
            .AsNoTracking()
            .Where(o =>
                o.Slug == slug.ToLowerInvariant() &&
                o.IsActive &&
                (o.AllowRegisteredSubmissions || o.AllowGuestSubmissions || o.AllowAnonymousSubmissions))
            .Select(o => (int?)o.Id)
            .SingleOrDefaultAsync(ct);
    }
}

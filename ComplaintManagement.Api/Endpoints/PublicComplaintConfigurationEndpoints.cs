using ComplaintManagement.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Endpoints;

public static class PublicComplaintConfigurationEndpoints
{
    public static void MapPublicComplaintConfigurationEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/public/organizations/{slug}")
            .AllowAnonymous()
            .RequireRateLimiting("public-intake")
            .WithTags("Public Complaint Configuration");

        group.MapGet("/categories", GetCategoriesAsync);
        group.MapGet("/departments", GetDepartmentsAsync);
        group.MapGet("/submission-options", async (string slug, ComplaintDbContext db, CancellationToken ct) =>
        {
            var options = await db.Organizations.AsNoTracking()
                .Where(o => o.Slug == slug.ToLowerInvariant() && o.IsActive &&
                    (o.AllowRegisteredSubmissions || o.AllowGuestSubmissions || o.AllowAnonymousSubmissions))
                .Select(o => new
                {
                    o.Name, o.Description, o.Website, o.PublicContactEmail,
                    o.AllowRegisteredSubmissions, o.AllowGuestSubmissions,
                    o.AllowAnonymousSubmissions, o.AnonymousRetentionDays
                })
                .SingleOrDefaultAsync(ct);
            return options is null ? Results.NotFound() : Results.Ok(options);
        });
    }

    private static IResult? ValidatePage(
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
            return Results.BadRequest(new
            {
                message = "Page must be between 1 and 1000000, and pageSize between 1 and 100."
            });
        }

        return null;
    }

    private static async Task<int?> GetOrganizationIdAsync(
        string slug,
        ComplaintDbContext db,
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

    private static async Task<IResult> GetCategoriesAsync(
        string slug,
        int? page,
        int? pageSize,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        var error = ValidatePage(
            page, pageSize, out var requestedPage, out var requestedPageSize);

        if (error is not null)
            return error;

        var organizationId = await GetOrganizationIdAsync(slug, db, ct);

        if (organizationId is null)
            return Results.NotFound();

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

        return Results.Ok(new
        {
            page = requestedPage,
            pageSize = requestedPageSize,
            totalCount,
            items
        });
    }

    private static async Task<IResult> GetDepartmentsAsync(
        string slug,
        int? page,
        int? pageSize,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        var error = ValidatePage(
            page, pageSize, out var requestedPage, out var requestedPageSize);

        if (error is not null)
            return error;

        var organizationId = await GetOrganizationIdAsync(slug, db, ct);

        if (organizationId is null)
            return Results.NotFound();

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

        return Results.Ok(new
        {
            page = requestedPage,
            pageSize = requestedPageSize,
            totalCount,
            items
        });
    }
}

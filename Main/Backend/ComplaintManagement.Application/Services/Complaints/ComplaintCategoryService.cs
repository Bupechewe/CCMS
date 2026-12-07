using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text.RegularExpressions;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.Complaints;

public sealed record CategoryRequest(
        string? Name,
        string? Code,
        string? Description,
        bool? IsActive);

public interface IComplaintCategoryService
{
    Task<ServiceResult> ListAsync(RequestContext ctx, int organizationId, CancellationToken ct);
    Task<ServiceResult> CreateAsync(RequestContext ctx, int organizationId, CategoryRequest request, CancellationToken ct);
    Task<ServiceResult> UpdateAsync(RequestContext ctx, int organizationId, int categoryId, CategoryRequest request, CancellationToken ct);
}

public sealed class ComplaintCategoryService(IApplicationDbContext db) : IComplaintCategoryService
{
    public async Task<ServiceResult> ListAsync(RequestContext ctx, int organizationId, CancellationToken ct)
    {
        if (await AuthorizedUserAsync(
            organizationId, ctx.User, db, ct) is null)
            return ServiceResults.Forbid();

        var categories = await db.ComplaintCategories
            .AsNoTracking()
            .Where(c => c.OrganizationId == organizationId)
            .OrderBy(c => c.Name)
            .ThenBy(c => c.Id)
            .Select(c => new
            {
                c.Id,
                c.Name,
                c.Code,
                c.Description,
                c.IsActive,
                c.CreatedAt
            })
            .ToListAsync(ct);

        return ServiceResults.Ok(categories);
    }

    public async Task<ServiceResult> CreateAsync(RequestContext ctx, int organizationId, CategoryRequest request, CancellationToken ct)
    {
        var userId = await AuthorizedUserAsync(
            organizationId, ctx.User, db, ct);

        if (userId is null)
            return ServiceResults.Forbid();

        var error = Validate(
            request, out var name, out var code,
            out var description);

        if (error is not null)
            return error;

        var category = new ComplaintCategory
        {
            OrganizationId = organizationId,
            Name = name,
            Code = code,
            Description = description,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        db.ComplaintCategories.Add(category);

        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId,
            ActorUserId = userId,
            EventType = "ComplaintCategoryCreated",
            OccurredAt = DateTime.UtcNow
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            return ServiceResults.Conflict(new
            {
                message = "A category with this code already exists."
            });
        }

        return ServiceResults.Created(
            $"/api/organizations/{organizationId}/categories/{category.Id}",
            new
            {
                category.Id,
                category.Name,
                category.Code,
                category.Description,
                category.IsActive,
                category.CreatedAt
            });
    }

    public async Task<ServiceResult> UpdateAsync(RequestContext ctx, int organizationId, int categoryId, CategoryRequest request, CancellationToken ct)
    {
        var userId = await AuthorizedUserAsync(
            organizationId, ctx.User, db, ct);

        if (userId is null)
            return ServiceResults.Forbid();

        var error = Validate(
            request, out var name, out var code,
            out var description);

        if (error is not null)
            return error;

        if (request.IsActive is null)
            return ServiceResults.BadRequest(new
            {
                message = "IsActive is required when updating a category."
            });

        var category = await db.ComplaintCategories
            .SingleOrDefaultAsync(c =>
                c.Id == categoryId &&
                c.OrganizationId == organizationId, ct);

        if (category is null)
            return ServiceResults.NotFound();

        category.Name = name;
        category.Code = code;
        category.Description = description;
        category.IsActive = request.IsActive.Value;

        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId,
            ActorUserId = userId,
            EventType = "ComplaintCategoryUpdated",
            OccurredAt = DateTime.UtcNow
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            return ServiceResults.Conflict(new
            {
                message = "A category with this code already exists."
            });
        }

        return ServiceResults.Ok(new
        {
            category.Id,
            category.Name,
            category.Code,
            category.Description,
            category.IsActive,
            category.CreatedAt
        });
    }

    private static async Task<int?> AuthorizedUserAsync(
        int organizationId,
        ClaimsPrincipal principal,
        IApplicationDbContext db,
        CancellationToken ct)
    {
        if (!int.TryParse(
            principal.FindFirstValue("sub"),
            out var userId))
            return null;

        var membership = await db.OrganizationMemberships
            .AsNoTracking()
            .Where(m =>
                m.OrganizationId == organizationId &&
                m.UserId == userId &&
                m.IsActive &&
                m.Organization.IsActive &&
                m.User.IsActive &&
                m.User.EmailConfirmed)
            .Select(m => m.Role)
            .SingleOrDefaultAsync(ct);

        return OrganizationRolePermissions.HasPermission(
            membership, OrganizationPermission.ManageCategories)
            ? userId
            : null;
    }

    private static ServiceResult? Validate(
        CategoryRequest request,
        out string name,
        out string code,
        out string? description)
    {
        name = request.Name?.Trim() ?? "";
        code = request.Code?.Trim().ToUpperInvariant() ?? "";
        description = request.Description?.Trim();

        if (name.Length is < 1 or > 150)
            return ServiceResults.BadRequest(new
            {
                message = "Category name must contain 1 to 150 characters."
            });

        if (!Regex.IsMatch(code, @"\A[A-Z0-9][A-Z0-9_-]{0,49}\z"))
            return ServiceResults.BadRequest(new
            {
                message = "Category code must contain 1 to 50 uppercase letters, numbers, hyphens or underscores."
            });

        if (description?.Length > 1000)
            return ServiceResults.BadRequest(new
            {
                message = "Description cannot exceed 1000 characters."
            });

        if (description?.Length == 0)
            description = null;

        return null;
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.GetBaseException() is SqlException sql &&
        sql.Number is 2601 or 2627;
}

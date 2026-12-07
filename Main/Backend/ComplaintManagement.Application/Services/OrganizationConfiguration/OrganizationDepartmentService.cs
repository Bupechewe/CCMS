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

namespace ComplaintManagement.Application.Services.OrganizationConfiguration;

public sealed record DepartmentRequest(
        string? Name,
        string? Code,
        string? Description,
        bool? IsActive);

public interface IOrganizationDepartmentService
{
    Task<ServiceResult> ListAsync(RequestContext ctx, int organizationId, CancellationToken ct);
    Task<ServiceResult> CreateAsync(RequestContext ctx, int organizationId, DepartmentRequest request, CancellationToken ct);
    Task<ServiceResult> UpdateAsync(RequestContext ctx, int organizationId, int departmentId, DepartmentRequest request, CancellationToken ct);
}

public sealed class OrganizationDepartmentService(IApplicationDbContext db) : IOrganizationDepartmentService
{
    public async Task<ServiceResult> ListAsync(RequestContext ctx, int organizationId, CancellationToken ct)
    {
        if (await AuthorizedUserAsync(
            organizationId, ctx.User, db, ct) is null)
            return ServiceResults.Forbid();

        var departments = await db.OrganizationDepartments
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

        return ServiceResults.Ok(departments);
    }

    public async Task<ServiceResult> CreateAsync(RequestContext ctx, int organizationId, DepartmentRequest request, CancellationToken ct)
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

        var department = new OrganizationDepartment
        {
            OrganizationId = organizationId,
            Name = name,
            Code = code,
            Description = description,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        db.OrganizationDepartments.Add(department);

        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId,
            ActorUserId = userId,
            EventType = "OrganizationDepartmentCreated",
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
                message = "A department with this code already exists."
            });
        }

        return ServiceResults.Created(
            $"/api/organizations/{organizationId}/departments/{department.Id}",
            new
            {
                department.Id,
                department.Name,
                department.Code,
                department.Description,
                department.IsActive,
                department.CreatedAt
            });
    }

    public async Task<ServiceResult> UpdateAsync(RequestContext ctx, int organizationId, int departmentId, DepartmentRequest request, CancellationToken ct)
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
                message = "IsActive is required when updating a department."
            });

        var department = await db.OrganizationDepartments
            .SingleOrDefaultAsync(c =>
                c.Id == departmentId &&
                c.OrganizationId == organizationId, ct);

        if (department is null)
            return ServiceResults.NotFound();

        department.Name = name;
        department.Code = code;
        department.Description = description;
        department.IsActive = request.IsActive.Value;

        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId,
            ActorUserId = userId,
            EventType = "OrganizationDepartmentUpdated",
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
                message = "A department with this code already exists."
            });
        }

        return ServiceResults.Ok(new
        {
            department.Id,
            department.Name,
            department.Code,
            department.Description,
            department.IsActive,
            department.CreatedAt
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
            membership, OrganizationPermission.ManageOrganization)
            ? userId
            : null;
    }

    private static ServiceResult? Validate(
        DepartmentRequest request,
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
                message = "Department name must contain 1 to 150 characters."
            });

        if (!Regex.IsMatch(code, @"\A[A-Z0-9][A-Z0-9_-]{0,49}\z"))
            return ServiceResults.BadRequest(new
            {
                message = "Department code must contain 1 to 50 uppercase letters, numbers, hyphens or underscores."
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

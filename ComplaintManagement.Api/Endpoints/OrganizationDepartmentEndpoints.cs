using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.RegularExpressions;
using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Models;
using ComplaintManagement.Api.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Endpoints;

public static class OrganizationDepartmentEndpoints
{
    public sealed record DepartmentRequest(
        string? Name,
        string? Code,
        string? Description,
        bool? IsActive);

    public static void MapOrganizationDepartmentEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(
            "/api/organizations/{organizationId:int}/departments")
            .RequireAuthorization()
            .WithTags("Complaint Departments");

        group.MapGet("", ListAsync);
        group.MapPost("", CreateAsync);
        group.MapPut("/{departmentId:int}", UpdateAsync);
    }

    private static async Task<int?> AuthorizedUserAsync(
        int organizationId,
        ClaimsPrincipal principal,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        if (!int.TryParse(
            principal.FindFirstValue(JwtRegisteredClaimNames.Sub),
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

    private static IResult? Validate(
        DepartmentRequest request,
        out string name,
        out string code,
        out string? description)
    {
        name = request.Name?.Trim() ?? "";
        code = request.Code?.Trim().ToUpperInvariant() ?? "";
        description = request.Description?.Trim();

        if (name.Length is < 1 or > 150)
            return Results.BadRequest(new
            {
                message = "Department name must contain 1 to 150 characters."
            });

        if (!Regex.IsMatch(code, @"\A[A-Z0-9][A-Z0-9_-]{0,49}\z"))
            return Results.BadRequest(new
            {
                message = "Department code must contain 1 to 50 uppercase letters, numbers, hyphens or underscores."
            });

        if (description?.Length > 1000)
            return Results.BadRequest(new
            {
                message = "Description cannot exceed 1000 characters."
            });

        if (description?.Length == 0)
            description = null;

        return null;
    }

    private static async Task<IResult> ListAsync(
        int organizationId,
        ClaimsPrincipal principal,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        if (await AuthorizedUserAsync(
            organizationId, principal, db, ct) is null)
            return Results.Forbid();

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

        return Results.Ok(departments);
    }

    private static async Task<IResult> CreateAsync(
        int organizationId,
        DepartmentRequest request,
        ClaimsPrincipal principal,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        var userId = await AuthorizedUserAsync(
            organizationId, principal, db, ct);

        if (userId is null)
            return Results.Forbid();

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
            return Results.Conflict(new
            {
                message = "A department with this code already exists."
            });
        }

        return Results.Created(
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

    private static async Task<IResult> UpdateAsync(
        int organizationId,
        int departmentId,
        DepartmentRequest request,
        ClaimsPrincipal principal,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        var userId = await AuthorizedUserAsync(
            organizationId, principal, db, ct);

        if (userId is null)
            return Results.Forbid();

        var error = Validate(
            request, out var name, out var code,
            out var description);

        if (error is not null)
            return error;

        if (request.IsActive is null)
            return Results.BadRequest(new
            {
                message = "IsActive is required when updating a department."
            });

        var department = await db.OrganizationDepartments
            .SingleOrDefaultAsync(c =>
                c.Id == departmentId &&
                c.OrganizationId == organizationId, ct);

        if (department is null)
            return Results.NotFound();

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
            return Results.Conflict(new
            {
                message = "A department with this code already exists."
            });
        }

        return Results.Ok(new
        {
            department.Id,
            department.Name,
            department.Code,
            department.Description,
            department.IsActive,
            department.CreatedAt
        });
    }

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.GetBaseException() is SqlException sql &&
        sql.Number is 2601 or 2627;
}

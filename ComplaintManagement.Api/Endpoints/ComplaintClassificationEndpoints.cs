using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Models;
using ComplaintManagement.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Endpoints;

public static class ComplaintClassificationEndpoints
{
    public static void MapComplaintClassificationEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPut(
            "/api/organizations/{organizationId:int}/complaints/{complaintId:int}/classification",
            UpdateClassificationAsync)
            .RequireAuthorization()
            .WithTags("Complaint Classification");
    }

    private static bool TryReadOptionalId(
        JsonElement root,
        string name,
        out int? value)
    {
        value = null;

        if (!root.TryGetProperty(name, out var element))
            return false;

        if (element.ValueKind == JsonValueKind.Null)
            return true;

        if (element.ValueKind != JsonValueKind.Number ||
            !element.TryGetInt32(out var id) ||
            id <= 0)
            return false;

        value = id;
        return true;
    }

    private static async Task<IResult> UpdateClassificationAsync(
        int organizationId,
        int complaintId,
        JsonElement request,
        ClaimsPrincipal principal,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        if (!int.TryParse(
                principal.FindFirstValue(JwtRegisteredClaimNames.Sub),
                out var userId))
            return Results.Unauthorized();

        var role = await db.OrganizationMemberships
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

        if (!OrganizationRolePermissions.HasPermission(
                role, OrganizationPermission.ManageCategories))
            return Results.Forbid();

        if (request.ValueKind != JsonValueKind.Object ||
            !TryReadOptionalId(request, "categoryId", out var categoryId) ||
            !TryReadOptionalId(request, "departmentId", out var departmentId) ||
            !TryReadOptionalId(request, "expectedCategoryId", out var expectedCategoryId) ||
            !TryReadOptionalId(request, "expectedDepartmentId", out var expectedDepartmentId))
        {
            return Results.BadRequest(new
            {
                message = "categoryId, departmentId, expectedCategoryId and expectedDepartmentId are required; each must be a positive integer or null."
            });
        }

        var complaint = await db.Complaints
            .SingleOrDefaultAsync(c =>
                c.Id == complaintId &&
                c.OrganizationId == organizationId, ct);

        if (complaint is null)
            return Results.NotFound();

        if (complaint.CategoryId != expectedCategoryId ||
            complaint.DepartmentId != expectedDepartmentId)
        {
            return Results.Conflict(new
            {
                message = "Complaint classification has changed. Reload before updating.",
                complaint.CategoryId,
                complaint.DepartmentId
            });
        }

        if (categoryId is int selectedCategoryId &&
            !await db.ComplaintCategories.AsNoTracking().AnyAsync(
                c => c.Id == selectedCategoryId &&
                     c.OrganizationId == organizationId &&
                     c.IsActive, ct))
        {
            return Results.BadRequest(new
            {
                message = "Selected category is invalid or inactive."
            });
        }

        if (departmentId is int selectedDepartmentId &&
            !await db.OrganizationDepartments.AsNoTracking().AnyAsync(
                d => d.Id == selectedDepartmentId &&
                     d.OrganizationId == organizationId &&
                     d.IsActive, ct))
        {
            return Results.BadRequest(new
            {
                message = "Selected department is invalid or inactive."
            });
        }

        if (complaint.CategoryId == categoryId &&
            complaint.DepartmentId == departmentId)
        {
            return Results.Ok(new
            {
                complaint.Id,
                complaint.OrganizationId,
                complaint.CategoryId,
                complaint.DepartmentId,
                changed = false
            });
        }

        var now = DateTime.UtcNow;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        // Compare and update in a single SQL statement.
        // Only one competing request with the same expected state can succeed.
        var updatedRows = await db.Complaints
            .Where(c =>
                c.Id == complaintId &&
                c.OrganizationId == organizationId &&
                c.CategoryId == expectedCategoryId &&
                c.DepartmentId == expectedDepartmentId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(c => c.CategoryId, categoryId)
                .SetProperty(c => c.DepartmentId, departmentId)
                .SetProperty(c => c.UpdatedAt, now), ct);

        if (updatedRows != 1)
        {
            return Results.Conflict(new
            {
                message = "Complaint classification has changed. Reload before updating."
            });
        }

        db.ComplaintClassificationHistory.Add(
            new ComplaintClassificationHistory
            {
                OrganizationId = organizationId,
                ComplaintId = complaint.Id,
                PreviousCategoryId = complaint.CategoryId,
                NewCategoryId = categoryId,
                PreviousDepartmentId = complaint.DepartmentId,
                NewDepartmentId = departmentId,
                ChangedByUserId = userId,
                OccurredAt = now
            });

        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId,
            ActorUserId = userId,
            EventType = "ComplaintClassificationChanged",
            OccurredAt = now
        });

        // The conditional update, history and audit event commit together.
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return Results.Ok(new
        {
            complaint.Id,
            complaint.OrganizationId,
            CategoryId = categoryId,
            DepartmentId = departmentId,
            changed = true
        });
    }
}

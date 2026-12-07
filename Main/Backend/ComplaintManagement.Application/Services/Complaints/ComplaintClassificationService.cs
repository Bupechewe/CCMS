using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using System.Text.Json;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.Complaints;

public interface IComplaintClassificationService
{
    Task<ServiceResult> UpdateClassificationAsync(RequestContext ctx, int organizationId, int complaintId, JsonElement request, CancellationToken ct);
}

public sealed class ComplaintClassificationService(IApplicationDbContext db) : IComplaintClassificationService
{
    public async Task<ServiceResult> UpdateClassificationAsync(RequestContext ctx, int organizationId, int complaintId, JsonElement request, CancellationToken ct)
    {
        if (!int.TryParse(
                ctx.User.FindFirstValue("sub"),
                out var userId))
            return ServiceResults.Unauthorized();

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
            return ServiceResults.Forbid();

        if (request.ValueKind != JsonValueKind.Object ||
            !TryReadOptionalId(request, "categoryId", out var categoryId) ||
            !TryReadOptionalId(request, "departmentId", out var departmentId) ||
            !TryReadOptionalId(request, "expectedCategoryId", out var expectedCategoryId) ||
            !TryReadOptionalId(request, "expectedDepartmentId", out var expectedDepartmentId))
        {
            return ServiceResults.BadRequest(new
            {
                message = "categoryId, departmentId, expectedCategoryId and expectedDepartmentId are required; each must be a positive integer or null."
            });
        }

        var complaint = await db.Complaints
            .SingleOrDefaultAsync(c =>
                c.Id == complaintId &&
                c.OrganizationId == organizationId, ct);

        if (complaint is null)
            return ServiceResults.NotFound();

        if (complaint.CategoryId != expectedCategoryId ||
            complaint.DepartmentId != expectedDepartmentId)
        {
            return ServiceResults.Conflict(new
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
            return ServiceResults.BadRequest(new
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
            return ServiceResults.BadRequest(new
            {
                message = "Selected department is invalid or inactive."
            });
        }

        if (complaint.CategoryId == categoryId &&
            complaint.DepartmentId == departmentId)
        {
            return ServiceResults.Ok(new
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
            return ServiceResults.Conflict(new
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

        return ServiceResults.Ok(new
        {
            complaint.Id,
            complaint.OrganizationId,
            CategoryId = categoryId,
            DepartmentId = departmentId,
            changed = true
        });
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
}

using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Notifications;

/// <summary>How a person relates to a complaint they may see.</summary>
public enum ComplaintAudience
{
    /// <summary>The person may not see the complaint.</summary>
    None,
    /// <summary>The registered account that submitted it. They see the tracking page only.</summary>
    Complainant,
    /// <summary>A member who may open the complaint page.</summary>
    Staff
}

/// <summary>
/// The one rule for "may this account see this complaint right now". Queueing, e-mail delivery, the
/// inbox, opening a notification and joining a live-update group all ask here, so they cannot disagree.
/// </summary>
public static class ComplaintVisibility
{
    public static async Task<ComplaintAudience> AudienceAsync(
        IApplicationDbContext db, int organizationId, int complaintId, int userId, CancellationToken ct)
    {
        var audiences = await AudiencesAsync(db, userId, [complaintId], ct);
        return audiences.TryGetValue(complaintId, out var found) && found.OrganizationId == organizationId
            ? found.Audience : ComplaintAudience.None;
    }

    /// <summary>The same rule for a page of complaints, without a query per complaint.</summary>
    public static async Task<IReadOnlyDictionary<int, (int OrganizationId, ComplaintAudience Audience)>> AudiencesAsync(
        IApplicationDbContext db, int userId, IReadOnlyCollection<int> complaintIds, CancellationToken ct)
    {
        var result = new Dictionary<int, (int, ComplaintAudience)>();
        if (complaintIds.Count == 0 ||
            !await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.IsActive && u.EmailConfirmed, ct))
            return result;

        var complaints = await db.Complaints.AsNoTracking()
            .Where(c => complaintIds.Contains(c.Id))
            .Select(c => new
            {
                c.Id, c.OrganizationId, c.SubmittedByUserId, c.AssignedToUserId, c.IsAnonymous,
                Role = db.OrganizationMemberships
                    .Where(m => m.OrganizationId == c.OrganizationId && m.UserId == userId &&
                        m.IsActive && m.Organization.IsActive)
                    .Select(m => m.Role)
                    .FirstOrDefault()
            })
            .ToListAsync(ct);

        foreach (var c in complaints)
        {
            var audience = ComplaintAudience.None;
            // A submitter never works their own complaint, whatever their role.
            if (c.SubmittedByUserId == userId)
            {
                if (!c.IsAnonymous) audience = ComplaintAudience.Complainant;
            }
            else if (c.Role is not null && CanOpenAsStaff(c.Role, c.AssignedToUserId == userId))
            {
                audience = ComplaintAudience.Staff;
            }

            result[c.Id] = (c.OrganizationId, audience);
        }

        return result;
    }

    public static bool CanOpenAsStaff(string role, bool isAssignee) =>
        OrganizationRolePermissions.HasPermission(role, OrganizationPermission.ViewOrganizationComplaints) ||
        (isAssignee && OrganizationRolePermissions.HasPermission(role, OrganizationPermission.ViewAssignedComplaints));
}

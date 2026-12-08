using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Security;

/// <summary>
/// A suspended organization: its staff are locked out, nothing new is accepted, complainants can still read
/// their complaint, and its emails, deadline alerts and scheduled deletions wait until it is restored.
/// </summary>
public static class OrganizationSuspension
{
    public const string Code = "organization_suspended";
    public const string StaffMessage = "This organization is suspended by the platform administrator.";
    public const string ReadOnlyMessage =
        "This organization is suspended. You can still read your complaint, but nothing can be added or changed.";

    public static Task<bool> IsSuspendedAsync(IApplicationDbContext db, int organizationId, CancellationToken ct) =>
        db.Organizations.AnyAsync(o => o.Id == organizationId && o.SuspendedAt != null, ct);

    public static ServiceResult ReadOnlyRefusal() =>
        ServiceResults.Json(new { code = Code, message = ReadOnlyMessage }, statusCode: 403);
}

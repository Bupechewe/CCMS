using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Security;

public static class PublicComplaintAccess
{
    public static IQueryable<Complaint> VisibleComplaints(string reference, HttpContext http, IApplicationDbContext db)
    {
        if (http.User.Identity?.IsAuthenticated != true)
            return CredentialComplaints(reference, http, db);

        var complaints = db.Complaints.Where(c => c.PublicReference == reference);
        if (!int.TryParse(http.User.FindFirstValue(JwtRegisteredClaimNames.Sub), out var userId))
            return complaints.Where(_ => false);

        return complaints.Where(c => c.SubmittedByUserId == userId &&
            c.SubmittedByUser!.IsActive && c.SubmittedByUser.EmailConfirmed);
    }

    public static IQueryable<Complaint> CredentialComplaints(string reference, HttpContext http, IApplicationDbContext db)
    {
        var complaints = db.Complaints.Where(c => c.PublicReference == reference && c.SubmittedByUserId == null);
        var token = http.Request.Headers["X-Guest-Access-Token"].ToString();
        if (string.IsNullOrWhiteSpace(token) || token.Length > 128)
            return complaints.Where(_ => false);

        var hash = HashToken(token);
        var now = DateTime.UtcNow;
        return complaints.Where(c =>
            (!c.IsAnonymous || (c.AnonymousContentPurgedAt == null &&
                c.SubmittedAt.AddDays(c.Organization.AnonymousRetentionDays) > now)) &&
            db.ComplaintGuestAccesses.Any(a => a.ComplaintId == c.Id &&
                a.TokenHash == hash && a.RevokedAt == null && a.ExpiresAt > now));
    }

    public static string StatusLabel(string? stage, bool initial, DateTime? resolvedAt = null,
        DateTime? closedAt = null, string? legacyStatus = null) => stage switch
    {
        "Closed" => "Closed",
        "Resolved" => "Resolved",
        "Active" => initial ? "Submitted" : "In progress",
        _ when closedAt.HasValue => "Closed",
        _ when resolvedAt.HasValue => "Resolved",
        _ => legacyStatus?.ToUpperInvariant() switch
        {
            "CLOSED" => "Closed",
            "RESOLVED" => "Resolved",
            "IN PROGRESS" or "IN_PROGRESS" => "In progress",
            _ => "Submitted"
        }
    };

    public static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static void Audit(IApplicationDbContext db, Complaint complaint, string eventType) =>
        AddAudit(db, complaint.OrganizationId, complaint.Id, eventType);

    public static async Task AuditAnonymousReadAsync(
        IApplicationDbContext db, int organizationId, int complaintId, bool isAnonymous, CancellationToken ct)
    {
        if (!isAnonymous) return;
        AddAudit(db, organizationId, complaintId, "AnonymousComplaintAccessed");
        await db.SaveChangesAsync(ct);
    }

    private static void AddAudit(IApplicationDbContext db, int organizationId, int complaintId, string eventType) =>
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId,
            TargetComplaintId = complaintId,
            EventType = eventType,
            OccurredAt = DateTime.UtcNow
        });
}

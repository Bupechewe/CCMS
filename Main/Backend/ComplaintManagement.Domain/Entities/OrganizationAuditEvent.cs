namespace ComplaintManagement.Domain.Entities;

/// <summary>Append-only organization-scoped security and administrative event.</summary>
public sealed class OrganizationAuditEvent
{
    public long Id { get; set; }
    public int OrganizationId { get; set; }
    public int? ActorUserId { get; set; }
    public int? TargetComplaintId { get; set; }
    public int? TargetUserId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string? TargetEmail { get; set; }
    public DateTime OccurredAt { get; set; }
}

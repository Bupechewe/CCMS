namespace ComplaintManagement.Domain.Entities;

/// <summary>Append-only record of complaint assignment and reassignment operations.</summary>
public sealed class ComplaintAssignmentHistory
{
    public long Id { get; set; }
    public int OrganizationId { get; set; }
    public int ComplaintId { get; set; }
    public int? PreviousAssigneeUserId { get; set; }
    public int? AssignedToUserId { get; set; }
    public int AssignedByUserId { get; set; }
    public string? Reason { get; set; }
    public DateTime OccurredAt { get; set; }
}

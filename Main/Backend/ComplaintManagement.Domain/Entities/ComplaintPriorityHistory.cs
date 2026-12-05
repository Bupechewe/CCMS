namespace ComplaintManagement.Domain.Entities;

/// <summary>Append-only record of priority changes.</summary>
public sealed class ComplaintPriorityHistory
{
    public long Id { get; set; }
    public int OrganizationId { get; set; }
    public int ComplaintId { get; set; }
    public string PreviousPriority { get; set; } = "Normal";
    public string NewPriority { get; set; } = "Normal";
    public int ChangedByUserId { get; set; }
    public string? Reason { get; set; }
    public DateTime OccurredAt { get; set; }
}

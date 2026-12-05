namespace ComplaintManagement.Domain.Entities;

/// <summary>Append-only record of workflow state and lifecycle operations.</summary>
public sealed class ComplaintLifecycleHistory
{
    public long Id { get; set; }
    public int OrganizationId { get; set; }
    public int ComplaintId { get; set; }
    public int? FromWorkflowStateId { get; set; }
    public int ToWorkflowStateId { get; set; }
    public int ActorUserId { get; set; }
    public string EventType { get; set; } = "StateTransition";
    public string? Reason { get; set; }
    public string? ResolutionSummary { get; set; }
    public DateTime OccurredAt { get; set; }
}

namespace ComplaintManagement.Domain.Entities;

public sealed class ComplaintSla
{
    public long Id { get; set; }

    public int OrganizationId { get; set; }
    public int ComplaintId { get; set; }
    public int PolicyId { get; set; }

    // Starts at 1. Reopening may create cycle 2, 3, etc.
    public int CycleNumber { get; set; }

    // Policy values are copied when the cycle is created.
    public int ResponseTargetMinutes { get; set; }
    public int ResolutionTargetMinutes { get; set; }

    public DateTime StartedAt { get; set; }
    public DateTime ResponseDueAt { get; set; }
    public DateTime ResolutionDueAt { get; set; }

    public DateTime? FirstResponseAt { get; set; }
    public DateTime? ResolvedAt { get; set; }

    // The time the cycle ended, including when reopened.
    public DateTime? EndedAt { get; set; }
}

namespace ComplaintManagement.Domain.Entities;

public class Complaint
{
    public int Id { get; set; }

    public int OrganizationId { get; set; }

    // Opaque public identifier; legacy/internal rows may remain null until backfilled.
    public string? PublicReference { get; set; }

    public Organization Organization { get; set; } = null!;

    // Tenant-scoped category and department selections.
    // Nullable to preserve existing complaints.
    public int? CategoryId { get; set; }

    public ComplaintCategory? Category { get; set; }

    public int? DepartmentId { get; set; }

    public OrganizationDepartment? Department { get; set; }


    public int? AssignedToUserId { get; set; }

    public User? AssignedToUser { get; set; }

    public int? SubmittedByUserId { get; set; }

    public User? SubmittedByUser { get; set; }

    public string Subject { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string Status { get; set; } = "Submitted";

    public string Priority { get; set; } = ComplaintPriority.Normal;

    public DateTime? ResolvedAt { get; set; }
    public int? ResolvedByUserId { get; set; }
    public string? ResolutionSummary { get; set; }
    public DateTime? ClosedAt { get; set; }
    public int? ClosedByUserId { get; set; }
    public DateTime? LastReopenedAt { get; set; }
    public int? LastReopenedByUserId { get; set; }

    public int? WorkflowStateId { get; set; }

    public WorkflowState? CurrentState { get; set; }

    public bool IsAnonymous { get; set; }

    public DateTime? AnonymousContentPurgedAt { get; set; }

    public string? GuestName { get; set; }

    public string? GuestEmail { get; set; }

    /// <summary>The terms the person accepted on the public form, and when. Null for complaints made
    /// elsewhere or before terms were recorded.</summary>
    public string? TermsVersion { get; set; }

    public DateTime? TermsAcceptedAt { get; set; }

    public DateTime SubmittedAt { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAt { get; set; }
}
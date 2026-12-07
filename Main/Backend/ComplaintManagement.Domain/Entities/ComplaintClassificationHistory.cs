namespace ComplaintManagement.Domain.Entities;

public sealed class ComplaintClassificationHistory
{
    public long Id { get; set; }

    public int OrganizationId { get; set; }

    public int ComplaintId { get; set; }

    public Complaint Complaint { get; set; } = null!;

    public int? PreviousCategoryId { get; set; }

    public int? NewCategoryId { get; set; }

    public int? PreviousDepartmentId { get; set; }

    public int? NewDepartmentId { get; set; }

    public int ChangedByUserId { get; set; }

    public DateTime OccurredAt { get; set; }
}

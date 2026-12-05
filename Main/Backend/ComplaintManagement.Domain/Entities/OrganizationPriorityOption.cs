namespace ComplaintManagement.Domain.Entities;

public sealed class OrganizationPriorityOption
{
    public int OrganizationId { get; set; }
    public string Priority { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; }
}

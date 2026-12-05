namespace ComplaintManagement.Domain.Entities;

public class WorkflowDefinition
{
    public int Id { get; set; }

    public int OrganizationId { get; set; }
    public Organization Organization { get; set; } = null!;

    public string Name { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public bool IsActive { get; set; } = true;
    public bool IsPublished { get; set; }
    public bool IsIntakeDefault { get; set; }
}
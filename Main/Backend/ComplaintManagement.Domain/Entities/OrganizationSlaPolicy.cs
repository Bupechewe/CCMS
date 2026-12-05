namespace ComplaintManagement.Domain.Entities;

public sealed class OrganizationSlaPolicy
{
    public int Id { get; set; }
    public int OrganizationId { get; set; }

    public bool IsActive { get; set; } = true;

    public int ResponseTargetMinutes { get; set; }
    public int ResolutionTargetMinutes { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

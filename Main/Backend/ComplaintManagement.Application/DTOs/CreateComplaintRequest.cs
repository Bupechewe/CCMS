namespace ComplaintManagement.Application.DTOs;

public sealed class CreateComplaintRequest
{
    // Organization identity is supplied in the route and independently authorized.
    // Submitter identity is always derived from the authenticated JWT.
    public string Subject { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    public int? CategoryId { get; set; }
    public int? DepartmentId { get; set; }

}

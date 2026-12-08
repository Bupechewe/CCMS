namespace ComplaintManagement.Application.DTOs;

public sealed class CreateOrganizationRequest
{
    public string Name { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;

    public string? Description { get; set; }
    public string? Website { get; set; }
    public string? PublicContactEmail { get; set; }
}

using System.ComponentModel.DataAnnotations;

namespace ComplaintManagement.Application.DTOs;

public sealed class CreateOrganizationRequest
{
    [Required]
    [StringLength(200, MinimumLength = 2)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [StringLength(100, MinimumLength = 2)]
    public string Slug { get; set; } = string.Empty;

    public string? Description { get; set; }
    public string? Website { get; set; }
    public string? PublicContactEmail { get; set; }
}

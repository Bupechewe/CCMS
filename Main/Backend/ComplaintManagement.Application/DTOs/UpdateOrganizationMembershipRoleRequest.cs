using System.ComponentModel.DataAnnotations;

namespace ComplaintManagement.Application.DTOs;

public sealed class UpdateOrganizationMembershipRoleRequest
{
    [Required, StringLength(50)]
    public string Role { get; set; } = string.Empty;
}

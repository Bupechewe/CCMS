using System.ComponentModel.DataAnnotations;

namespace ComplaintManagement.Application.DTOs;

public sealed class AcceptOrganizationInvitationRequest
{
    [Required, StringLength(200)]
    public string Token { get; set; } = string.Empty;
}

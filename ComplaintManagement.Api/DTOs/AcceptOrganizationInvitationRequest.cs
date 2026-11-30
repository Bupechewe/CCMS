using System.ComponentModel.DataAnnotations;

namespace ComplaintManagement.Api.DTOs;

public sealed class AcceptOrganizationInvitationRequest
{
    [Required, StringLength(200)]
    public string Token { get; set; } = string.Empty;
}

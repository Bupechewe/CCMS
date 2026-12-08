namespace ComplaintManagement.Application.DTOs;

public sealed class CreateOrganizationInvitationRequest
{
    public string Email { get; set; } = string.Empty;

    public string Role { get; set; } = string.Empty;
}

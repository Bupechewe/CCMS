namespace ComplaintManagement.Application.DTOs;

public sealed class RegisterRequest
{
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string ConfirmPassword { get; set; } = string.Empty;
    public string? ContinueTo { get; set; }

    public string? InvitationToken { get; set; }
}

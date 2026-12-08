namespace ComplaintManagement.Application.DTOs;

public sealed class ConfirmEmailRequest
{
    public string UserId { get; set; } = string.Empty;

    public string Token { get; set; } = string.Empty;
}

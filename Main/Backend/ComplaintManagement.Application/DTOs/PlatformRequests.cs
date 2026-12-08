namespace ComplaintManagement.Application.DTOs;

/// <summary>Every change a platform administrator makes says why.</summary>
public class AdminActionRequest
{
    public string Reason { get; set; } = string.Empty;
}

public sealed class AddPlatformAdminRequest : AdminActionRequest
{
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
}

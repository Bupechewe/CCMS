namespace ComplaintManagement.Application.Configuration;

/// <summary>
/// Used only to create the first platform administrator. A live server reads these from outside Git, for
/// example environment variables; there is no built-in default.
/// </summary>
public sealed class PlatformAdminOptions
{
    public string? Email { get; set; }
    public string? FullName { get; set; }
    public string? Password { get; set; }
}

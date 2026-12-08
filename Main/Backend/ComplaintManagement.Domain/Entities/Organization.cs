namespace ComplaintManagement.Domain.Entities;

public class Organization
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;

    public string? Description { get; set; }

    public string? Website { get; set; }

    public string? PublicContactEmail { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTimeOffset? SetupCompletedAt { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Set while a platform administrator has suspended the organization. It is also inactive then.</summary>
    public DateTime? SuspendedAt { get; set; }

    // Registered submissions are enabled by default to preserve existing tenant behavior.
    public bool AllowRegisteredSubmissions { get; set; } = true;

    // Guest intake is opt-in for each organization.
    public bool AllowGuestSubmissions { get; set; } = false;

    public bool AllowAnonymousSubmissions { get; set; }

    public int AnonymousRetentionDays { get; set; } = 365;
}

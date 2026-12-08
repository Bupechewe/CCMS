namespace ComplaintManagement.Domain.Entities;

public sealed class UserNotificationPreference
{
    public long Id { get; set; }

    /// <summary>Null is the account-level choice, for complaints in organizations the person is not a
    /// member of.</summary>
    public int? OrganizationId { get; set; }

    public int UserId { get; set; }

    public bool EmailEnabled { get; set; } = true;

    public bool InAppEnabled { get; set; } = true;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

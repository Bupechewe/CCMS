namespace ComplaintManagement.Domain.Entities;

public sealed class InAppNotification
{
    public long Id { get; set; }

    public int OrganizationId { get; set; }

    public int ComplaintId { get; set; }

    public int RecipientUserId { get; set; }

    public string EventType { get; set; } = string.Empty;

    public string DeduplicationKey { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? ReadAt { get; set; }
}

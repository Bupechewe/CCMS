namespace ComplaintManagement.Domain.Entities;

public sealed class NotificationOutboxMessage
{
    public long Id { get; set; }

    public int OrganizationId { get; set; }

    public int ComplaintId { get; set; }

    public int RecipientUserId { get; set; }

    public string EventType { get; set; } = string.Empty;

    public string DeduplicationKey { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime NextAttemptAt { get; set; } = DateTime.UtcNow;

    public int AttemptCount { get; set; }

    public DateTime? LeaseExpiresAt { get; set; }

    public Guid? LeaseToken { get; set; }

    public DateTime? SentAt { get; set; }

    public DateTime? FailedAt { get; set; }

    public string? LastErrorCode { get; set; }
}

namespace ComplaintManagement.Domain.Entities;

public sealed class ComplaintSlaEscalation
{
    public long Id { get; set; }

    public int OrganizationId { get; set; }
    public int ComplaintId { get; set; }
    public long ComplaintSlaId { get; set; }

    // Response or Resolution.
    public string DeadlineType { get; set; } = string.Empty;

    public DateTime DueAt { get; set; }
    public DateTime EscalatedAt { get; set; }

    // Event delivery may be added through the notification outbox.
    public DateTime? NotificationQueuedAt { get; set; }
}

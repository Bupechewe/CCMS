namespace ComplaintManagement.Domain.Entities;

/// <summary>Append-only record of sign-ins, sign-outs and lockouts. It never holds passwords or tokens.</summary>
public sealed class AccountAuditEvent
{
    public long Id { get; set; }
    /// <summary>Null when the sign-in named no existing account. The attempted address is not kept.</summary>
    public int? UserId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public DateTime OccurredAt { get; set; }
    public string? IpAddress { get; set; }
    public string? CorrelationId { get; set; }
}

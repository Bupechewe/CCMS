namespace ComplaintManagement.Domain.Entities;

/// <summary>Append-only record of account and platform events. It never holds passwords, codes or tokens.</summary>
public sealed class AccountAuditEvent
{
    public long Id { get; set; }
    /// <summary>Null when the sign-in named no existing account. The attempted address is not kept.</summary>
    public int? UserId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public DateTime OccurredAt { get; set; }
    public string? IpAddress { get; set; }
    public string? CorrelationId { get; set; }

    /// <summary>The platform administrator who made the change. Null when the account holder acted.</summary>
    public int? ActorUserId { get; set; }
    /// <summary>The organization a platform change was made to.</summary>
    public int? OrganizationId { get; set; }
    /// <summary>Why the administrator made the change, in their own words.</summary>
    public string? Reason { get; set; }
    /// <summary>What changed, in a short fixed phrase.</summary>
    public string? Details { get; set; }
}

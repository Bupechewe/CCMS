namespace ComplaintManagement.Application.Configuration;

/// <summary>How long account audit records are kept.</summary>
public sealed class AccountAuditOptions
{
    /// <summary>Records older than this many days are deleted; missing or 0 keeps them all.</summary>
    public int RetentionDays { get; set; }

    /// <summary>How often old records are removed; missing or 0 turns the job off.</summary>
    public int CleanupIntervalHours { get; set; }
}

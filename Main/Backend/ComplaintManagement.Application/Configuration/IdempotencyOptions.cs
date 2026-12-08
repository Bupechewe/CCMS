namespace ComplaintManagement.Application.Configuration;

/// <summary>Section "Idempotency".</summary>
public sealed class IdempotencyOptions
{
    /// <summary>How long a completed request can be replayed.</summary>
    public int RetentionHours { get; set; } = 24;

    /// <summary>How often expired records are deleted. 0 turns the cleanup job off.</summary>
    public int CleanupIntervalMinutes { get; set; } = 60;

    public TimeSpan Retention() => TimeSpan.FromHours(Math.Clamp(RetentionHours, 1, 24 * 30));
}

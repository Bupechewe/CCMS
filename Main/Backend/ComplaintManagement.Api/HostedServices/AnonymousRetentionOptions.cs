namespace ComplaintManagement.Api.HostedServices;

public sealed class AnonymousRetentionOptions
{
    // Defaults to 0. A missing value or 0 turns the job off. How long content is kept is set per organization.
    public int IntervalMinutes { get; set; }

    /// <summary>The cleanup interval, or null when the job is off.</summary>
    public TimeSpan? CleanupInterval() => IntervalMinutes > 0
        ? TimeSpan.FromMinutes(Math.Min(IntervalMinutes, 24 * 60 * 30))
        : null;
}

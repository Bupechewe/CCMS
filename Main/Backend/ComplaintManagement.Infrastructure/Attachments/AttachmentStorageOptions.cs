namespace ComplaintManagement.Infrastructure.Attachments;

public sealed class AttachmentStorageOptions
{
    // Resolved relative to the API content root. This directory must not be under wwwroot.
    public string RootPath { get; set; } = "../../ccms-private-storage";

    // Both settings default to 0. A missing value or 0 turns the cleanup job off.
    public int RetentionDays { get; set; }
    public int PurgeIntervalHours { get; set; }

    /// <summary>The cleanup interval, or null when the job is off.</summary>
    public TimeSpan? CleanupInterval() => RetentionDays > 0 && PurgeIntervalHours > 0
        ? TimeSpan.FromHours(Math.Min(PurgeIntervalHours, 24 * 30))
        : null;
}

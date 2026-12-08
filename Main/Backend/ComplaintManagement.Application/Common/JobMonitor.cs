using System.Collections.Concurrent;

namespace ComplaintManagement.Application.Common;

public sealed record JobStatus(string Name, bool Enabled, DateTime? LastRunAt, bool? LastRunSucceeded);

/// <summary>When each background job last ran, for the health page. Kept in memory, so it starts empty.</summary>
public sealed class JobMonitor(TimeProvider clock)
{
    public const string AttachmentCleanup = "Attachment cleanup";
    public const string AnonymousRetention = "Anonymous complaint retention";
    public const string NotificationDelivery = "Notification email delivery";
    public const string DeadlineAlerts = "Deadline alerts";
    public const string RetryRecordCleanup = "Retry record cleanup";
    public const string AccountCleanup = "Account cleanup";
    public const string AccountDeletion = "Account deletion";
    public const string AccountAuditRetention = "Account audit retention";

    private readonly ConcurrentDictionary<string, JobStatus> _jobs = new();

    public void Configured(string name, bool enabled) =>
        _jobs.AddOrUpdate(name, _ => new JobStatus(name, enabled, null, null), (_, job) => job with { Enabled = enabled });

    public void Ran(string name, bool succeeded)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        _jobs.AddOrUpdate(name, _ => new JobStatus(name, true, now, succeeded),
            (_, job) => job with { LastRunAt = now, LastRunSucceeded = succeeded });
    }

    public IReadOnlyList<JobStatus> All() => [.. _jobs.Values.OrderBy(job => job.Name, StringComparer.Ordinal)];
}

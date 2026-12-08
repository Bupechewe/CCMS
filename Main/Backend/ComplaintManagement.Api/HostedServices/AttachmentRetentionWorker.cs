using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using ComplaintManagement.Infrastructure.Attachments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Api.HostedServices;

/// <summary>Purges file bytes after the configured retention period while preserving audit metadata.</summary>
public sealed class AttachmentRetentionWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<AttachmentRetentionWorker> logger,
    IOptions<AttachmentStorageOptions> options,
    JobMonitor? jobs = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        jobs?.Configured(JobMonitor.AttachmentCleanup, options.Value.CleanupInterval() is not null);
        if (options.Value.CleanupInterval() is not { } interval)
        {
            logger.LogWarning("Attachment cleanup is off. Deleted and expired attachment files stay in storage.");
            return;
        }

        await Task.Yield(); // Let the application finish starting before the first run.
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                var run = await PurgeExpiredAsync(stoppingToken);
                logger.LogInformation("Attachment cleanup finished: {Purged} purged, {Skipped} skipped.",
                    run.Purged, run.Skipped);
                jobs?.Ran(JobMonitor.AttachmentCleanup, run.Skipped == 0);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                jobs?.Ran(JobMonitor.AttachmentCleanup, false);
                logger.LogError(ex, "Attachment retention purge failed; it will be retried at the next interval.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task<(int Purged, int Skipped)> PurgeExpiredAsync(CancellationToken ct)
    {
        const int batchSize = 100;
        var retentionDays = Math.Min(options.Value.RetentionDays, 3650);
        if (retentionDays <= 0) return (0, 0);
        var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
        var purged = 0;
        var skipped = 0;
        var batchCount = 0;
        do
        {
            List<(long Id, int OrganizationId, int ComplaintId, string StorageKey)> expired;
            using (var queryScope = scopeFactory.CreateScope())
            {
                var queryDb = queryScope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
                var rows = await queryDb.ComplaintAttachments.AsNoTracking()
                    .Where(a => a.DeletedAt != null && a.StorageKey != null && a.PurgedAt == null &&
                        // Files of a suspended organization are kept until it is restored.
                        !queryDb.Organizations.Any(o => o.Id == a.OrganizationId && o.SuspendedAt != null) &&
                        (a.DeletedAt <= cutoff || queryDb.Complaints.Any(c =>
                            c.Id == a.ComplaintId && c.OrganizationId == a.OrganizationId && c.AnonymousContentPurgedAt != null)))
                    .OrderBy(a => a.DeletedAt).ThenBy(a => a.Id)
                    .Select(a => new { a.Id, a.OrganizationId, a.ComplaintId, a.StorageKey })
                    .Take(batchSize).ToListAsync(ct);
                expired = rows.Select(a => (a.Id, a.OrganizationId, a.ComplaintId, a.StorageKey!)).ToList();
            }

            batchCount = expired.Count;
            var skippedBefore = skipped;
            foreach (var item in expired)
            {
                try
                {
                    using var itemScope = scopeFactory.CreateScope();
                    var db = itemScope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
                    var storage = itemScope.ServiceProvider.GetRequiredService<IAttachmentStorage>();
                    // Checked again in case the organization was suspended while this batch was running.
                    if (await OrganizationSuspension.IsSuspendedAsync(db, item.OrganizationId, ct)) continue;
                    await storage.DeleteAsync(item.StorageKey, ct);
                    var row = await db.ComplaintAttachments.FirstOrDefaultAsync(a => a.Id == item.Id && a.StorageKey == item.StorageKey, ct);
                    if (row is null) continue;
                    var now = DateTime.UtcNow;
                    row.StorageKey = null;
                    row.PurgedAt = now;
                    db.OrganizationAuditEvents.Add(Audit(item.OrganizationId, item.ComplaintId, "ComplaintAttachmentPurged", now));
                    await db.SaveChangesAsync(ct);
                    purged++;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    skipped++;
                    logger.LogWarning(ex, "Could not purge attachment metadata record {AttachmentId}; it will be retried.", item.Id);
                    await AuditSkipAsync(item.OrganizationId, item.ComplaintId, ct);
                }
            }

            // A skipped item stays in the queue, so stop here and retry at the next interval.
            if (skipped > skippedBefore) break;
        }
        while (batchCount == batchSize);

        return (purged, skipped);
    }

    private async Task AuditSkipAsync(int organizationId, int complaintId, CancellationToken ct)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            db.OrganizationAuditEvents.Add(Audit(organizationId, complaintId, "ComplaintAttachmentPurgeSkipped", DateTime.UtcNow));
            await db.SaveChangesAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { logger.LogError(ex, "Could not record a skipped attachment purge."); }
    }

    private static OrganizationAuditEvent Audit(int organizationId, int complaintId, string eventType, DateTime occurredAt) =>
        new()
        {
            OrganizationId = organizationId, TargetComplaintId = complaintId,
            EventType = eventType, OccurredAt = occurredAt
        };
}

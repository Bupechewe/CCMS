using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Api.HostedServices;

internal sealed class AnonymousComplaintRetentionWorker(
    IServiceScopeFactory scopes, ILogger<AnonymousComplaintRetentionWorker> logger,
    IOptions<AnonymousRetentionOptions> options, JobMonitor jobs) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        jobs.Configured(JobMonitor.AnonymousRetention, options.Value.CleanupInterval() is not null);
        if (options.Value.CleanupInterval() is not { } interval)
        {
            logger.LogWarning("Anonymous complaint retention is off. Expired anonymous content is not removed.");
            return;
        }

        await Task.Yield(); // Let the application finish starting before the first run.
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
                var checkedCount = 0;
                var skipped = 0;
                int batch;
                do
                {
                    var skippedBefore = skipped;
                    batch = await PurgeBatchAsync(db, stoppingToken, () => skipped++);
                    checkedCount += batch;
                    db.ChangeTracker.Clear();
                    if (skipped - skippedBefore == batch) break;
                }
                while (batch == 100);

                logger.LogInformation("Anonymous retention finished: {Purged} purged, {Skipped} skipped.",
                    checkedCount - skipped, skipped);
                jobs.Ran(JobMonitor.AnonymousRetention, true);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                jobs.Ran(JobMonitor.AnonymousRetention, false);
                logger.LogError(ex, "Anonymous complaint retention failed; it will be retried.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal static async Task<int> PurgeBatchAsync(
        IApplicationDbContext db, CancellationToken ct, Action? onSkipped = null)
    {
        var now = DateTime.UtcNow;
        var candidates = await db.Complaints.AsNoTracking()
            .Where(c => c.IsAnonymous && c.AnonymousContentPurgedAt == null && c.Organization.SuspendedAt == null &&
                c.SubmittedAt.AddDays(c.Organization.AnonymousRetentionDays) <= now)
            .OrderBy(c => c.SubmittedAt).ThenBy(c => c.Id).Select(c => new { c.Id, c.OrganizationId })
            .Take(100).ToListAsync(ct);

        foreach (var candidate in candidates)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.LockOrganizationAsync(candidate.OrganizationId, ct);
            var complaint = await db.Complaints.FromSql(
                $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {candidate.Id} AND [OrganizationId] = {candidate.OrganizationId}")
                .Where(c => c.IsAnonymous && c.AnonymousContentPurgedAt == null && c.Organization.SuspendedAt == null &&
                    c.SubmittedAt.AddDays(c.Organization.AnonymousRetentionDays) <= now)
                .SingleOrDefaultAsync(ct);
            if (complaint is null)
            {
                // It stopped being eligible after the batch was selected.
                db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
                {
                    OrganizationId = candidate.OrganizationId, TargetComplaintId = candidate.Id,
                    EventType = "AnonymousComplaintPurgeSkipped", OccurredAt = now
                });
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                db.ChangeTracker.Clear();
                onSkipped?.Invoke();
                continue;
            }

            complaint.Subject = "Anonymous complaint (content expired)";
            complaint.Description = string.Empty;
            complaint.ResolutionSummary = null;
            complaint.AnonymousContentPurgedAt = now;
            await db.ComplaintMessages.Where(m => m.ComplaintId == complaint.Id && m.OrganizationId == complaint.OrganizationId)
                .ExecuteDeleteAsync(ct);
            await db.ComplaintLifecycleHistory.Where(h => h.ComplaintId == complaint.Id && h.OrganizationId == complaint.OrganizationId)
                .ExecuteUpdateAsync(s => s.SetProperty(h => h.Reason, (string?)null)
                    .SetProperty(h => h.ResolutionSummary, (string?)null), ct);
            await db.ComplaintAssignmentHistory.Where(h => h.ComplaintId == complaint.Id && h.OrganizationId == complaint.OrganizationId)
                .ExecuteUpdateAsync(s => s.SetProperty(h => h.Reason, (string?)null), ct);
            await db.ComplaintPriorityHistory.Where(h => h.ComplaintId == complaint.Id && h.OrganizationId == complaint.OrganizationId)
                .ExecuteUpdateAsync(s => s.SetProperty(h => h.Reason, (string?)null), ct);
            await db.ComplaintGuestAccesses.Where(a => a.ComplaintId == complaint.Id && a.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.RevokedAt, now), ct);
            await db.ComplaintAttachments.Where(a => a.ComplaintId == complaint.Id && a.OrganizationId == complaint.OrganizationId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.OriginalFileName, "Expired attachment")
                    .SetProperty(a => a.Sha256Hash, string.Empty)
                    .SetProperty(a => a.DeletedAt, a => a.DeletedAt ?? now)
                    .SetProperty(a => a.DeletionReason, "Anonymous retention expired."), ct);
            PublicComplaintAccess.Audit(db, complaint, "AnonymousComplaintContentPurged");
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            db.ChangeTracker.Clear();
        }

        return candidates.Count;
    }
}

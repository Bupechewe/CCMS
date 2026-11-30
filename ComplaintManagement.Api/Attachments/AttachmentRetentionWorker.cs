using ComplaintManagement.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Api.Attachments;

/// <summary>Purges file bytes after the configured retention period while preserving audit metadata.</summary>
public sealed class AttachmentRetentionWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<AttachmentRetentionWorker> logger,
    IOptions<AttachmentStorageOptions> options) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await PurgeExpiredAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Attachment retention purge failed; it will be retried at the next interval."); }
        }
    }

    private async Task PurgeExpiredAsync(CancellationToken ct)
    {
        var retentionDays = Math.Clamp(options.Value.RetentionDays, 1, 3650);
        var cutoff = DateTime.UtcNow.AddDays(-retentionDays);
        List<(long Id, string StorageKey)> expired;
        using (var queryScope = scopeFactory.CreateScope())
        {
            var queryDb = queryScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var rows = await queryDb.ComplaintAttachments.AsNoTracking()
                .Where(a => a.DeletedAt != null && a.StorageKey != null && a.PurgedAt == null &&
                    (a.DeletedAt <= cutoff || queryDb.Complaints.Any(c =>
                        c.Id == a.ComplaintId && c.OrganizationId == a.OrganizationId && c.AnonymousContentPurgedAt != null)))
                .OrderBy(a => a.DeletedAt).Select(a => new { a.Id, a.StorageKey }).Take(100).ToListAsync(ct);
            expired = rows.Select(a => (Id: a.Id, StorageKey: a.StorageKey!)).ToList();
        }

        foreach (var item in expired)
        {
            try
            {
                using var itemScope = scopeFactory.CreateScope();
                var db = itemScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
                var storage = itemScope.ServiceProvider.GetRequiredService<IAttachmentStorage>();
                await storage.DeleteAsync(item.StorageKey, ct);
                var row = await db.ComplaintAttachments.FirstOrDefaultAsync(a => a.Id == item.Id && a.StorageKey == item.StorageKey, ct);
                if (row is null) continue;
                row.StorageKey = null;
                row.PurgedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { logger.LogWarning(ex, "Could not purge attachment metadata record {AttachmentId}; it will be retried.", item.Id); }
        }
    }
}

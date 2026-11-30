using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Services;

internal sealed class AnonymousComplaintRetentionWorker(
    IServiceScopeFactory scopes, ILogger<AnonymousComplaintRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
                while (await PurgeBatchAsync(db, stoppingToken) == 100)
                    db.ChangeTracker.Clear();
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Anonymous complaint retention failed; it will be retried.");
            }

        }
    }

    internal static async Task<int> PurgeBatchAsync(ComplaintDbContext db, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var candidates = await db.Complaints.AsNoTracking()
            .Where(c => c.IsAnonymous && c.AnonymousContentPurgedAt == null &&
                c.SubmittedAt.AddDays(c.Organization.AnonymousRetentionDays) <= now)
            .OrderBy(c => c.SubmittedAt).ThenBy(c => c.Id).Select(c => new { c.Id, c.OrganizationId })
            .Take(100).ToListAsync(ct);

        foreach (var candidate in candidates)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.LockOrganizationAsync(candidate.OrganizationId, ct);
            var complaint = await db.Complaints.FromSqlInterpolated(
                $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {candidate.Id} AND [OrganizationId] = {candidate.OrganizationId}")
                .Where(c => c.IsAnonymous && c.AnonymousContentPurgedAt == null &&
                    c.SubmittedAt.AddDays(c.Organization.AnonymousRetentionDays) <= now)
                .SingleOrDefaultAsync(ct);
            if (complaint is null) continue;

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

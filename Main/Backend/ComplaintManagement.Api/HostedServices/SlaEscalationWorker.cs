using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services.Notifications;
using ComplaintManagement.Domain.Entities;
using System.Data;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.HostedServices;

public sealed class SlaEscalationWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<SlaEscalationWorker> _logger;
    private readonly JobMonitor _jobs;

    public SlaEscalationWorker(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<SlaEscalationWorker> logger,
        JobMonitor jobs)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _logger = logger;
        _jobs = jobs;
    }

    protected override async Task ExecuteAsync(
        CancellationToken stoppingToken)
    {
        _jobs.Configured(JobMonitor.DeadlineAlerts, _configuration.GetValue<bool>("SlaEscalation:Enabled"));
        if (!_configuration.GetValue<bool>("SlaEscalation:Enabled"))
        {
            _logger.LogInformation(
                "SLA escalation worker is disabled.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessPendingOnceAsync(stoppingToken);
                _jobs.Ran(JobMonitor.DeadlineAlerts, true);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception)
            {
                _jobs.Ran(JobMonitor.DeadlineAlerts, false);
                _logger.LogError(
                    "SLA escalation processing failed; will retry.");
            }

            try
            {
                await Task.Delay(
                    TimeSpan.FromSeconds(30), stoppingToken);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    // Explicit execution for deterministic integration testing.
    public async Task ProcessPendingOnceAsync(
        CancellationToken ct = default)
    {
        List<long> ids;

        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<IApplicationDbContext>();

            var now = DateTime.UtcNow;

            // A breach is historical: a late response or resolution
            // remains a breach even after its timestamp is recorded.
            // Exclude already-recorded breaches to prevent starvation
            // of other SLA cycles during repeated batches.
            ids = await db.ComplaintSlas
                .AsNoTracking()
                .Where(s =>
                    (s.ResponseDueAt <= now &&
                     (s.EndedAt == null ||
                      s.EndedAt > s.ResponseDueAt) &&
                     (s.FirstResponseAt == null ||
                      s.FirstResponseAt > s.ResponseDueAt) &&
                     !db.ComplaintSlaEscalations.Any(e =>
                         e.ComplaintSlaId == s.Id &&
                         e.DeadlineType == "Response"))
                    ||
                    (s.ResolutionDueAt <= now &&
                     (s.EndedAt == null ||
                      s.EndedAt > s.ResolutionDueAt) &&
                     (s.ResolvedAt == null ||
                      s.ResolvedAt > s.ResolutionDueAt) &&
                     !db.ComplaintSlaEscalations.Any(e =>
                         e.ComplaintSlaId == s.Id &&
                         e.DeadlineType == "Resolution")))
                // Deadline alerts of a suspended organization wait until it is restored.
                .Where(s => !db.Organizations.Any(o => o.Id == s.OrganizationId && o.SuspendedAt != null))
                .OrderBy(s => s.Id)
                .Select(s => s.Id)
                .Take(20)
                .ToListAsync(ct);
        }

        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                await ProcessCycleAsync(id, ct);
            }
            catch (OperationCanceledException)
                when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                _logger.LogError(
                    "SLA escalation processing failed for cycle {CycleId}.",
                    id);
            }
        }
    }

    private async Task ProcessCycleAsync(
        long cycleId,
        CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();

        var db = scope.ServiceProvider
            .GetRequiredService<IApplicationDbContext>();

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, ct);

        // Serialize competing processors on the same SLA cycle.
        var cycle = await db.ComplaintSlas
            .FromSql(
                $"SELECT * FROM [ComplaintSlas] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {cycleId}")
            .SingleOrDefaultAsync(ct);

        if (cycle is null || await OrganizationSuspension.IsSuspendedAsync(db, cycle.OrganizationId, ct))
            return;

        var now = DateTime.UtcNow;

        var responseBreached =
            cycle.ResponseDueAt <= now &&
            (cycle.EndedAt == null ||
             cycle.EndedAt > cycle.ResponseDueAt) &&
            (cycle.FirstResponseAt == null ||
             cycle.FirstResponseAt > cycle.ResponseDueAt);

        var resolutionBreached =
            cycle.ResolutionDueAt <= now &&
            (cycle.EndedAt == null ||
             cycle.EndedAt > cycle.ResolutionDueAt) &&
            (cycle.ResolvedAt == null ||
             cycle.ResolvedAt > cycle.ResolutionDueAt);

        if (!responseBreached && !resolutionBreached)
        {
            await transaction.CommitAsync(ct);
            return;
        }

        // We record historical breaches even for finished cycles,
        // but send new escalation emails only for active cycles.
        int[] recipients = [];

        if (cycle.EndedAt is null)
        {
            var memberships = await db.OrganizationMemberships
                .AsNoTracking()
                .Where(m =>
                    m.OrganizationId == cycle.OrganizationId &&
                    m.IsActive &&
                    m.Organization.IsActive &&
                    m.User.IsActive &&
                    m.User.EmailConfirmed &&
                    m.User.Email != null)
                .Select(m => new { m.UserId, m.Role })
                .ToListAsync(ct);

            recipients = memberships
                .Where(m =>
                    OrganizationRole.TryNormalize(
                        m.Role, out var role) &&
                    role is OrganizationRole.Owner
                        or OrganizationRole.Administrator)
                .Select(m => m.UserId)
                .Distinct()
                .ToArray();
        }

        foreach (var deadlineType in
            new[] { "Response", "Resolution" })
        {
            if (deadlineType == "Response" && !responseBreached)
                continue;

            if (deadlineType == "Resolution" && !resolutionBreached)
                continue;

            var alreadyRecorded =
                await db.ComplaintSlaEscalations.AnyAsync(e =>
                    e.ComplaintSlaId == cycle.Id &&
                    e.DeadlineType == deadlineType, ct);

            if (alreadyRecorded)
                continue;

            var eventType = deadlineType == "Response"
                ? "SlaResponseOverdue"
                : "SlaResolutionOverdue";

            var escalation = new ComplaintSlaEscalation
            {
                OrganizationId = cycle.OrganizationId,
                ComplaintId = cycle.ComplaintId,
                ComplaintSlaId = cycle.Id,
                DeadlineType = deadlineType,
                DueAt = deadlineType == "Response"
                    ? cycle.ResponseDueAt
                    : cycle.ResolutionDueAt,
                EscalatedAt = now
            };

            db.ComplaintSlaEscalations.Add(escalation);

            // Generate the escalation ID within the same transaction.
            await db.SaveChangesAsync(ct);

            var queuedBefore =
                db.NotificationOutboxMessages.Local.Count +
                db.InAppNotifications.Local.Count;

            foreach (var recipientId in recipients)
            {
                await NotificationChannelRouter.QueueAsync(
                    db,
                    cycle.OrganizationId,
                    cycle.ComplaintId,
                    recipientId,
                    eventType,
                    $"sla:{escalation.Id}:user:{recipientId}",
                    ct);
            }

            var queuedAfter =
                db.NotificationOutboxMessages.Local.Count +
                db.InAppNotifications.Local.Count;

            if (queuedAfter > queuedBefore)
            {
                escalation.NotificationQueuedAt = now;
                await db.SaveChangesAsync(ct);
            }
        }

        await transaction.CommitAsync(ct);
    }
}

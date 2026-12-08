using ComplaintManagement.Application.Interfaces;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.LiveUpdates;

/// <summary>Sends queued signals, after first removing anyone whose access has changed.</summary>
internal sealed class LiveSignalDispatcher(
    LiveSignalQueue queue,
    LiveConnectionGuard guard,
    IHubContext<LiveHub> hub,
    IServiceScopeFactory scopes,
    ILogger<LiveSignalDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var batch in queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await DispatchAsync(batch, stoppingToken);
                }
                catch (Exception error)
                {
                    // A query cancelled by shutdown can surface as a database error rather than a
                    // cancellation. Neither may take the application down.
                    if (stoppingToken.IsCancellationRequested) return;
                    logger.LogWarning("Live update signals could not be sent ({ErrorType}).", error.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task DispatchAsync(LiveSignalBatch batch, CancellationToken ct)
    {
        var recheck = batch.AccessChanged.ToHashSet();
        recheck.UnionWith(batch.Complaints.Where(c => c.FormerAssigneeUserId is not null)
            .Select(c => c.FormerAssigneeUserId!.Value));
        // 0 means everyone: an organization changed.
        if (recheck.Count > 0)
            await guard.CheckAsync(recheck.Contains(0) ? null : recheck, ct);

        foreach (var userId in batch.Inboxes.Distinct())
            await hub.Clients.Group(LiveGroups.Account(userId)).SendAsync("inboxChanged", ct);

        if (batch.Complaints.Count == 0) return;

        var ids = batch.Complaints.Select(c => c.ComplaintId).Distinct().ToArray();
        Dictionary<int, int?> assignees;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            assignees = await db.Complaints.AsNoTracking()
                .Where(c => ids.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.AssignedToUserId, ct);
        }

        var queues = new HashSet<(string Group, int OrganizationId)>();
        foreach (var change in batch.Complaints.DistinctBy(c => c.ComplaintId))
        {
            await hub.Clients.Group(LiveGroups.Complaint(change.ComplaintId)).SendAsync(
                "complaintChanged", new { change.OrganizationId, change.ComplaintId }, ct);
        }

        foreach (var change in batch.Complaints)
        {
            queues.Add((LiveGroups.Queue(change.OrganizationId), change.OrganizationId));
            if (assignees.GetValueOrDefault(change.ComplaintId) is int assignee)
                queues.Add((LiveGroups.Account(assignee), change.OrganizationId));
            if (change.FormerAssigneeUserId is int former)
                queues.Add((LiveGroups.Account(former), change.OrganizationId));
        }

        foreach (var (group, organizationId) in queues)
            await hub.Clients.Group(group).SendAsync("queueChanged", new { organizationId }, ct);
    }
}

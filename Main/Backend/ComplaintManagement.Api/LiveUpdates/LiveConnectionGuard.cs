using ComplaintManagement.Application.Interfaces;
using Microsoft.AspNetCore.SignalR;

namespace ComplaintManagement.Api.LiveUpdates;

/// <summary>
/// Disconnects ended sessions and removes connections from groups they may no longer hear. Runs when an
/// account or membership changes, and on a timer to catch expiry.
/// </summary>
internal sealed class LiveConnectionGuard(
    LiveConnections connections, IHubContext<LiveHub> hub, IServiceScopeFactory scopes)
{
    public async Task CheckAsync(IReadOnlySet<int>? userIds, CancellationToken ct)
    {
        var selected = connections.All().Where(c => userIds is null || userIds.Contains(c.UserId)).ToList();
        if (selected.Count == 0) return;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();

        foreach (var connection in selected)
        {
            var id = connection.Context.ConnectionId;
            if (!await LiveAccess.SessionIsValidAsync(db, connection, ct))
            {
                connections.Remove(id);
                connection.Context.Abort();
                continue;
            }

            foreach (var (complaintId, organizationId) in connection.Complaints)
            {
                if (await LiveAccess.MayFollowComplaintAsync(db, connection.UserId, organizationId, complaintId, ct))
                    continue;
                connection.Complaints.TryRemove(complaintId, out _);
                await hub.Groups.RemoveFromGroupAsync(id, LiveGroups.Complaint(complaintId), ct);
            }

            foreach (var organizationId in connection.Organizations.Keys)
            {
                if (await LiveAccess.MayFollowQueueAsync(db, connection.UserId, organizationId, ct)) continue;
                connection.Organizations.TryRemove(organizationId, out _);
                await hub.Groups.RemoveFromGroupAsync(id, LiveGroups.Queue(organizationId), ct);
            }
        }
    }
}

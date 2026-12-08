using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ComplaintManagement.Api.Security;
using ComplaintManagement.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace ComplaintManagement.Api.LiveUpdates;

/// <summary>
/// Sends signals only: "inboxChanged", "queueChanged" and "complaintChanged", with identifiers at most.
/// The client asks to follow a complaint or a queue, and the server decides.
/// </summary>
[Authorize]
internal sealed class LiveHub(LiveConnections connections, IApplicationDbContext db) : Hub
{
    public const string Path = "/api/hubs/live";

    public override async Task OnConnectedAsync()
    {
        if (!int.TryParse(Context.User?.FindFirstValue(JwtRegisteredClaimNames.Sub), out var userId) ||
            !long.TryParse(Context.User.FindFirstValue(JwtRegisteredClaimNames.Exp), out var expires))
        {
            Context.Abort();
            return;
        }

        connections.Add(new LiveConnection(Context, userId,
            Context.User.FindFirstValue(AccountSession.VersionClaim) ?? string.Empty,
            DateTimeOffset.FromUnixTimeSeconds(expires).UtcDateTime,
            Guid.TryParse(Context.User.FindFirstValue(AccountSession.FamilyClaim), out var family) ? family : null));
        // Chosen by the server from the token: nobody can ask for another person's inbox.
        await Groups.AddToGroupAsync(Context.ConnectionId, LiveGroups.Account(userId), Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        connections.Remove(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    public async Task JoinComplaint(int organizationId, int complaintId)
    {
        var connection = await RequireSessionAsync();
        if (!await LiveAccess.MayFollowComplaintAsync(db, connection.UserId, organizationId, complaintId, Context.ConnectionAborted))
            throw new HubException("You cannot follow this complaint.");
        connection.Complaints[complaintId] = organizationId;
        await Groups.AddToGroupAsync(Context.ConnectionId, LiveGroups.Complaint(complaintId), Context.ConnectionAborted);
    }

    public async Task LeaveComplaint(int complaintId)
    {
        connections.Find(Context.ConnectionId)?.Complaints.TryRemove(complaintId, out _);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, LiveGroups.Complaint(complaintId), Context.ConnectionAborted);
    }

    public async Task JoinQueue(int organizationId)
    {
        var connection = await RequireSessionAsync();
        if (!await LiveAccess.MayFollowQueueAsync(db, connection.UserId, organizationId, Context.ConnectionAborted))
            throw new HubException("You cannot follow this queue.");
        connection.Organizations[organizationId] = true;
        await Groups.AddToGroupAsync(Context.ConnectionId, LiveGroups.Queue(organizationId), Context.ConnectionAborted);
    }

    public async Task LeaveQueue(int organizationId)
    {
        connections.Find(Context.ConnectionId)?.Organizations.TryRemove(organizationId, out _);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, LiveGroups.Queue(organizationId), Context.ConnectionAborted);
    }

    // The token was checked when the connection opened; it may have been revoked or expired since.
    private async Task<LiveConnection> RequireSessionAsync()
    {
        var connection = connections.Find(Context.ConnectionId);
        if (connection is not null && await LiveAccess.SessionIsValidAsync(db, connection, Context.ConnectionAborted))
            return connection;
        Context.Abort();
        throw new HubException("Your session has ended.");
    }
}

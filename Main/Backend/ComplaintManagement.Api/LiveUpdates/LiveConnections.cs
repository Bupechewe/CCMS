using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace ComplaintManagement.Api.LiveUpdates;

/// <summary>One open connection and the groups the server let it join.</summary>
internal sealed class LiveConnection(
    HubCallerContext context, int userId, string sessionVersion, DateTime expiresAt, Guid? sessionFamily)
{
    public HubCallerContext Context { get; } = context;
    public int UserId { get; } = userId;
    public string SessionVersion { get; } = sessionVersion;
    public DateTime ExpiresAt { get; } = expiresAt;
    public Guid? SessionFamily { get; } = sessionFamily;

    /// <summary>Complaint id to organization id.</summary>
    public ConcurrentDictionary<int, int> Complaints { get; } = new();
    public ConcurrentDictionary<int, bool> Organizations { get; } = new();
}

/// <summary>The open connections of this server. In memory: a second server would need a backplane.</summary>
internal sealed class LiveConnections
{
    private readonly ConcurrentDictionary<string, LiveConnection> _connections = new();

    public void Add(LiveConnection connection) => _connections[connection.Context.ConnectionId] = connection;
    public void Remove(string connectionId) => _connections.TryRemove(connectionId, out _);
    public LiveConnection? Find(string connectionId) => _connections.GetValueOrDefault(connectionId);
    public IReadOnlyList<LiveConnection> All() => [.. _connections.Values];
}

internal static class LiveGroups
{
    public static string Account(int userId) => $"account:{userId}";
    public static string Complaint(int complaintId) => $"complaint:{complaintId}";
    public static string Queue(int organizationId) => $"queue:{organizationId}";
}

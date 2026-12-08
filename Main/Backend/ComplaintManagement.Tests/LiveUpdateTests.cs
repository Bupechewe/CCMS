using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace ComplaintManagement.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class LiveUpdateTests(SqlServerFixture sqlServer) : NotificationTestBase(sqlServer)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private sealed class Listener(HubConnection connection) : IAsyncDisposable
    {
        public HubConnection Connection { get; } = connection;
        public ConcurrentQueue<(string Signal, string Payload)> Received { get; } = new();
        public TaskCompletionSource Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task WaitFor(string signal)
        {
            var until = DateTime.UtcNow + Patience;
            while (Received.All(r => r.Signal != signal))
            {
                Assert.True(DateTime.UtcNow < until, $"No {signal} signal arrived.");
                await Task.Delay(50, Ct);
            }
        }

        public ValueTask DisposeAsync() => Connection.DisposeAsync();
    }

    private HubConnection Build(string? token) => new HubConnectionBuilder()
        .WithUrl(new Uri(Factory.Server.BaseAddress, "api/hubs/live"), options =>
        {
            options.Transports = HttpTransportType.LongPolling;
            options.HttpMessageHandlerFactory = _ => Factory.Server.CreateHandler();
            options.AccessTokenProvider = () => Task.FromResult(token);
        })
        .Build();

    private async Task<Listener> ConnectAsync(int userId, string? token = null)
    {
        var listener = new Listener(Build(token ?? CreateToken(userId)));
        listener.Connection.On("inboxChanged", () => listener.Received.Enqueue(("inboxChanged", "")));
        foreach (var signal in new[] { "queueChanged", "complaintChanged" })
            listener.Connection.On<JsonElement>(signal, payload => listener.Received.Enqueue((signal, payload.GetRawText())));
        listener.Connection.Closed += _ =>
        {
            listener.Closed.TrySetResult();
            return Task.CompletedTask;
        };
        await listener.Connection.StartAsync(Ct);
        // A hub call completing shows the server has finished setting the connection up.
        await listener.Connection.InvokeAsync("LeaveComplaint", 0, Ct);
        return listener;
    }

    private async Task<string> TokenForAsync(int userId, TimeSpan lifetime, string? stamp = null)
    {
        stamp ??= await Db(db => db.Users.Where(u => u.Id == userId).Select(u => u.SecurityStamp!).SingleAsync(Ct));
        var now = DateTime.UtcNow;
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(Issuer, Audience,
            [
                new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
                new Claim("session_version", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stamp))))
            ],
            now.AddSeconds(-5), now + lifetime,
            new SigningCredentials(new SymmetricSecurityKey(Convert.FromBase64String(SigningKey)), SecurityAlgorithms.HmacSha256)));
    }

    [Fact]
    public async Task Connecting_NeedsAValidCurrentToken()
    {
        var revoked = await TokenForAsync(_userId, TimeSpan.FromMinutes(5), stamp: "old-stamp");
        foreach (var token in new[] { null, "not-a-token", revoked })
        {
            await using var connection = Build(token);
            var error = await Assert.ThrowsAsync<HttpRequestException>(() => connection.StartAsync(Ct));
            Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        }

        await using var valid = await ConnectAsync(_userId);
        Assert.Equal(HubConnectionState.Connected, valid.Connection.State);
    }

    [Fact]
    public async Task QueryStringTokens_WorkForTheHubOnly_KeepTheProtections_AndStayOutOfLogs()
    {
        var token = CreateToken(_userId);
        using var negotiate = await Client.PostAsync($"/api/hubs/live/negotiate?negotiateVersion=1&access_token={token}", null, Ct);
        Assert.Equal(HttpStatusCode.OK, negotiate.StatusCode);
        Assert.Contains("frame-ancestors 'none'", Assert.Single(negotiate.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", Assert.Single(negotiate.Headers.GetValues("X-Content-Type-Options")));
        Assert.NotEmpty(negotiate.Headers.GetValues("X-Correlation-ID"));

        using var elsewhere = await Client.GetAsync($"/api/me?access_token={token}", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, elsewhere.StatusCode);
        Assert.DoesNotContain(token, ReadLog());
    }

    [Fact]
    public async Task JoiningWhatYouCannotView_IsRefused()
    {
        var complainant = await CreateOutsiderAsync();
        var assigned = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var unassigned = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var foreign = await CreateMemberAsync("OrganizationAdministrator", _organizationBId);
        await ArrangeComplaintAsync(complainant, assigned.UserId);

        foreach (var userId in new[] { complainant, unassigned.UserId, foreign.UserId })
        {
            await using var listener = await ConnectAsync(userId);
            await Assert.ThrowsAsync<HubException>(() => listener.Connection.InvokeAsync("JoinComplaint", _organizationAId, _complaintAId, Ct));
            await Assert.ThrowsAsync<HubException>(() => listener.Connection.InvokeAsync("JoinQueue", _organizationAId, Ct));
        }

        // Naming your own organization with another's complaint does not work either.
        await using var other = await ConnectAsync(foreign.UserId);
        await Assert.ThrowsAsync<HubException>(() => other.Connection.InvokeAsync("JoinComplaint", _organizationBId, _complaintAId, Ct));

        await using var handler = await ConnectAsync(assigned.UserId);
        await handler.Connection.InvokeAsync("JoinComplaint", _organizationAId, _complaintAId, Ct);
        await Assert.ThrowsAsync<HubException>(() => handler.Connection.InvokeAsync("JoinQueue", _organizationAId, Ct));
        await using var owner = await ConnectAsync(_userId);
        await owner.Connection.InvokeAsync("JoinQueue", _organizationAId, Ct);
        await owner.Connection.InvokeAsync("JoinComplaint", _organizationAId, _complaintAId, Ct);
    }

    [Fact]
    public async Task Signals_ReachOnlyTheRightPeople_AndCarryNoContent()
    {
        var complainant = await CreateOutsiderAsync();
        var assigned = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var foreign = await CreateMemberAsync("OrganizationAdministrator", _organizationBId);
        var reference = await ArrangeComplaintAsync(complainant, assigned.UserId);

        await using var handler = await ConnectAsync(assigned.UserId);
        await handler.Connection.InvokeAsync("JoinComplaint", _organizationAId, _complaintAId, Ct);
        await using var owner = await ConnectAsync(_userId);
        await owner.Connection.InvokeAsync("JoinQueue", _organizationAId, Ct);
        await using var theirs = await ConnectAsync(complainant);
        await using var outside = await ConnectAsync(foreign.UserId);
        await Task.Delay(500, Ct); // Let signals from the arrangement drain.
        foreach (var listener in new[] { handler, owner, theirs, outside }) listener.Received.Clear();

        // An internal note: staff hear a change; the complainant must not learn that anything happened.
        await StaffMessageAsync(_userId, "InternalNote", "SECRET-NOTE");
        await handler.WaitFor("complaintChanged");
        await owner.WaitFor("queueChanged");
        await Task.Delay(500, Ct);
        Assert.Empty(theirs.Received);
        Assert.Empty(outside.Received);

        await ComplainantReplyAsync(complainant, reference, "SECRET-REPLY");
        await handler.WaitFor("inboxChanged");

        await StaffMessageAsync(_userId, "PublicReply", "SECRET-PUBLIC");
        await theirs.WaitFor("inboxChanged");
        await Task.Delay(500, Ct);
        Assert.All(theirs.Received, r => Assert.Equal(("inboxChanged", ""), r));
        Assert.Empty(outside.Received);

        foreach (var (signal, payload) in handler.Received.Concat(owner.Received))
        {
            Assert.DoesNotContain("SECRET", payload);
            Assert.DoesNotContain("Tenant A", payload);
            if (signal == "inboxChanged") continue;
            using var json = JsonDocument.Parse(payload);
            var names = json.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(signal == "complaintChanged" ? new[] { "complaintId", "organizationId" } : ["organizationId"], names);
        }
    }

    [Fact]
    public async Task AHandlerRemovedFromAComplaint_StopsHearingAboutIt()
    {
        var assigned = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        await ArrangeComplaintAsync(null, assigned.UserId);
        await using var handler = await ConnectAsync(assigned.UserId);
        await handler.Connection.InvokeAsync("JoinComplaint", _organizationAId, _complaintAId, Ct);
        await using var owner = await ConnectAsync(_userId);
        await owner.Connection.InvokeAsync("JoinComplaint", _organizationAId, _complaintAId, Ct);

        await SendAsync(AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/assignment"),
            new { assignedToUserId = (int?)null }, HttpStatusCode.OK);
        await handler.WaitFor("queueChanged"); // Told that their queue changed.
        await Task.Delay(500, Ct);
        handler.Received.Clear();
        owner.Received.Clear();

        await StaffMessageAsync(_userId, "InternalNote", "After removal");
        await owner.WaitFor("complaintChanged");
        await Task.Delay(500, Ct);
        Assert.Empty(handler.Received);
    }

    [Fact]
    public async Task SigningOutEverywhere_DisconnectsLiveConnections()
    {
        await using var listener = await ConnectAsync(_userId);

        await SendAsync(AuthorizedRequest(HttpMethod.Post, "/api/me/sessions/revoke"), expected: HttpStatusCode.NoContent);

        await listener.Closed.Task.WaitAsync(Patience, Ct);
    }

    [Fact]
    public async Task AskingToDeleteTheAccount_DisconnectsLiveConnectionsAtOnce()
    {
        var (userId, _) = await CreateAccountAsync();
        await using var listener = await ConnectAsync(userId);

        await SendAsync(AuthorizedRequestAs(userId, HttpMethod.Post, "/api/me/deletion"),
            new { currentPassword = AccountPassword }, HttpStatusCode.OK);

        await listener.Closed.Task.WaitAsync(Patience, Ct);
    }

    [Fact]
    public async Task ADeactivatedAccount_IsDisconnected()
    {
        await using var listener = await ConnectAsync(_userId);

        // Changed behind change tracking, so only the periodic check can notice.
        await Db(db => db.Users.Where(u => u.Id == _userId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.IsActive, false), Ct));

        await listener.Closed.Task.WaitAsync(Patience, Ct);
    }

    [Fact]
    public async Task AnExpiredSession_IsDisconnected()
    {
        var token = await TokenForAsync(_userId, TimeSpan.FromSeconds(4));
        await using var listener = await ConnectAsync(_userId, token);

        await listener.Closed.Task.WaitAsync(Patience, Ct);
    }
}

using System.Net;
using System.Text.Json;
using ComplaintManagement.Application.Services.Notifications;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ComplaintManagement.Tests;

/// <summary>The account inbox: what it shows, where it leads and who can read it.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class NotificationInboxTests(SqlServerFixture sqlServer) : NotificationTestBase(sqlServer)
{
    private const string Inbox = "/api/me/notifications";

    private async Task<int> UnreadAsync(int userId) =>
        (await ReadAsync(userId, HttpMethod.Get, Inbox + "/unread-count")).GetProperty("unreadCount").GetInt32();

    [Fact]
    public async Task UnreadCount_MarkOneRead_AndMarkAllRead()
    {
        await ArrangeComplaintAsync(null);
        var first = await AddInboxItemAsync(_userId);
        await AddInboxItemAsync(_userId);
        await AddInboxItemAsync(_userId);
        var other = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        await AddInboxItemAsync(other.UserId);
        Assert.Equal(3, await UnreadAsync(_userId));

        var read = await ReadAsync(_userId, HttpMethod.Patch, $"{Inbox}/{first}/read");
        var again = await ReadAsync(_userId, HttpMethod.Patch, $"{Inbox}/{first}/read");
        Assert.Equal(read.GetProperty("readAt").GetDateTime(), again.GetProperty("readAt").GetDateTime());
        Assert.Equal(2, await UnreadAsync(_userId));

        var all = await ReadAsync(_userId, HttpMethod.Post, Inbox + "/read-all");
        Assert.Equal(2, all.GetProperty("updated").GetInt32());
        Assert.Equal(0, await UnreadAsync(_userId));
        Assert.Equal(1, await UnreadAsync(other.UserId));
    }

    [Fact]
    public async Task Entries_UsePlainWords_AndOpeningLeadsToTheRightPageAndMarksRead()
    {
        var complainant = await CreateOutsiderAsync();
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var reference = await ArrangeComplaintAsync(complainant, handler.UserId);
        await StaffMessageAsync(handler.UserId, "PublicReply", "Reply text stays out");
        await ComplainantReplyAsync(complainant, reference, "Answer text stays out");

        var theirs = await ReadAsync(complainant, HttpMethod.Get, Inbox);
        var item = Assert.Single(theirs.GetProperty("items").EnumerateArray().ToList());
        Assert.Equal("New reply from the organization", item.GetProperty("eventName").GetString());
        Assert.Equal("Tenant A complaint", item.GetProperty("title").GetString());
        Assert.Equal(reference, item.GetProperty("reference").GetString());
        Assert.DoesNotContain("stays out", theirs.GetRawText());
        Assert.DoesNotContain(Description, theirs.GetRawText());
        var opened = await ReadAsync(complainant, HttpMethod.Post, $"{Inbox}/{item.GetProperty("id").GetInt64()}/open");
        Assert.Equal("tracking", opened.GetProperty("destination").GetString());
        Assert.Equal(reference, opened.GetProperty("reference").GetString());
        Assert.Equal(JsonValueKind.Null, opened.GetProperty("complaintId").ValueKind);
        Assert.Equal(0, await UnreadAsync(complainant));

        var staff = Assert.Single((await ReadAsync(handler.UserId, HttpMethod.Get, Inbox))
            .GetProperty("items").EnumerateArray().ToList());
        Assert.Equal("New reply from the complainant", staff.GetProperty("eventName").GetString());
        var staffOpened = await ReadAsync(handler.UserId, HttpMethod.Post, $"{Inbox}/{staff.GetProperty("id").GetInt64()}/open");
        Assert.Equal("complaint", staffOpened.GetProperty("destination").GetString());
        Assert.Equal(_complaintAId, staffOpened.GetProperty("complaintId").GetInt32());
        Assert.Equal(_organizationAId, staffOpened.GetProperty("organizationId").GetInt32());
        Assert.Equal(0, await UnreadAsync(handler.UserId));
    }

    [Theory]
    [InlineData("deactivated")]
    [InlineData("unassigned")]
    public async Task AfterAccessIsLost_NothingAboutTheComplaintIsShown(string how)
    {
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var reference = await ArrangeComplaintAsync(null, handler.UserId);
        var id = await AddInboxItemAsync(handler.UserId);
        if (how == "deactivated") await DeactivateMembershipAsync(handler.MembershipId);
        else await ArrangeComplaintAsync(null);

        var list = await ReadAsync(handler.UserId, HttpMethod.Get, Inbox);
        var item = Assert.Single(list.GetProperty("items").EnumerateArray().ToList());
        Assert.False(item.GetProperty("available").GetBoolean());
        var opened = await ReadAsync(handler.UserId, HttpMethod.Post, $"{Inbox}/{id}/open");
        Assert.Equal("unavailable", opened.GetProperty("destination").GetString());
        Assert.Equal(JsonValueKind.Null, opened.GetProperty("complaintId").ValueKind);

        foreach (var text in new[] { list.GetRawText(), opened.GetRawText() })
        {
            Assert.DoesNotContain("Tenant A", text);
            Assert.DoesNotContain(reference, text);
        }
    }

    [Fact]
    public async Task AnotherOrganizationsPeople_NeverReceiveOrReadItsNotifications()
    {
        var outsider = await CreateMemberAsync("OrganizationAdministrator", _organizationBId);
        await ArrangeComplaintAsync(null);
        var id = await AddInboxItemAsync(_userId);

        Assert.Empty((await ReadAsync(outsider.UserId, HttpMethod.Get, Inbox)).GetProperty("items").EnumerateArray());
        Assert.Equal(0, await UnreadAsync(outsider.UserId));
        await ReadAsync(outsider.UserId, HttpMethod.Post, $"{Inbox}/{id}/open", expected: HttpStatusCode.NotFound);
        await ReadAsync(outsider.UserId, HttpMethod.Patch, $"{Inbox}/{id}/read", expected: HttpStatusCode.NotFound);
        await ReadAsync(outsider.UserId, HttpMethod.Post, Inbox + "/read-all");
        Assert.Null(await Db(db => db.InAppNotifications.Where(n => n.Id == id).Select(n => n.ReadAt).SingleAsync(Ct)));

        // Even a direct attempt to queue for them does nothing.
        await Db(async db =>
        {
            await NotificationChannelRouter.QueueAsync(db, _organizationAId, _complaintAId, outsider.UserId,
                NotificationEvents.Assigned, "cross-tenant", Ct);
            await db.SaveChangesAsync(Ct);
            return 0;
        });
        Assert.False(await Db(db => db.InAppNotifications.AnyAsync(n => n.RecipientUserId == outsider.UserId, Ct)));
        Assert.False(await Db(db => db.NotificationOutboxMessages.AnyAsync(n => n.RecipientUserId == outsider.UserId, Ct)));
    }

    [Fact]
    public async Task Inbox_RequiresSignIn_AndPages()
    {
        using var anonymous = await Client.GetAsync(Inbox, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        await ArrangeComplaintAsync(null);
        for (var i = 0; i < 3; i++) await AddInboxItemAsync(_userId);
        var first = await ReadAsync(_userId, HttpMethod.Get, Inbox + "?limit=2");
        Assert.True(first.GetProperty("hasMore").GetBoolean());
        var rest = await ReadAsync(_userId, HttpMethod.Get, $"{Inbox}?limit=2&beforeId={first.GetProperty("nextBeforeId").GetInt64()}");
        Assert.Single(rest.GetProperty("items").EnumerateArray().ToList());
        await ReadAsync(_userId, HttpMethod.Get, Inbox + "?limit=101", expected: HttpStatusCode.BadRequest);
    }
}

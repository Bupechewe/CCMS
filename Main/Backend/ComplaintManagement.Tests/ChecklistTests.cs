using System.Net;
using System.Text.Json;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ComplaintManagement.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class ChecklistTests(SqlServerFixture sqlServer) : PlatformTestBase(sqlServer)
{
    private const string Path = "/api/me/checklist";

    [Theory]
    [InlineData("Complainant", "complainant", "backup-codes,submit-complaint,follow-progress")]
    [InlineData("ComplaintHandler", "handler", "open-queue,reply,update-status,backup-codes")]
    [InlineData("Member", "staff", "browse-queue,open-complaint,notification-settings,backup-codes")]
    [InlineData("OrganizationAdministrator", "organization-admin", "complete-setup,invite-colleague,confirm-legal-text,submission-settings")]
    [InlineData("Owner", "organization-admin", "complete-setup,invite-colleague,confirm-legal-text,submission-settings")]
    public async Task EachRoleGetsItsOwnShortList(string membershipRole, string role, string steps)
    {
        var (userId, _) = await CreateMemberAsync(membershipRole, _organizationAId);

        var list = Assert.Single(await ListsAsync(userId));

        Assert.Equal(role, list.GetProperty("role").GetString());
        Assert.False(list.GetProperty("dismissed").GetBoolean());
        Assert.Equal(steps.Split(','), Steps(list).Keys);
        Assert.All(Steps(list).Values, done => Assert.False(done));
    }

    [Fact]
    public async Task APlatformAdministrator_AndAPersonWithoutAnOrganization_HaveTheirOwnLists()
    {
        var (adminId, _) = await CreateAdminAsync();
        var admin = Assert.Single(await ListsAsync(adminId));
        Assert.Equal("platform-admin", admin.GetProperty("role").GetString());
        Assert.Equal(["backup-codes", "second-admin", "check-health"], Steps(admin).Keys);
        Assert.False(Steps(admin)["second-admin"]);
        await CreateAdminAsync();
        Assert.True(Steps(Assert.Single(await ListsAsync(adminId)))["second-admin"]);

        var outsider = await CreateOutsiderAsync();
        Assert.Equal("complainant", Assert.Single(await ListsAsync(outsider)).GetProperty("role").GetString());
    }

    [Fact]
    public async Task AnAccountWithSeveralRoles_GetsOneListForEach()
    {
        var (userId, _) = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        await Db(async db =>
        {
            db.OrganizationMemberships.Add(new() { OrganizationId = _organizationBId, UserId = userId, Role = "Owner", IsActive = true });
            return await db.SaveChangesAsync(Ct);
        });

        var roles = (await ListsAsync(userId)).Select(l => l.GetProperty("role").GetString()).ToList();

        Assert.Equal(["handler", "organization-admin"], roles);
    }

    [Fact]
    public async Task StepsTickThemselvesWhenTheSystemSeesTheWork()
    {
        var (handlerId, _) = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        await ArrangeComplaintAsync(null, handlerId);
        await StaffMessageAsync(handlerId, "PublicReply", "We are looking into it.");
        Assert.True(Steps(Assert.Single(await ListsAsync(handlerId)))["reply"]);

        var before = Steps(Assert.Single(await ListsAsync(_userId)));
        Assert.False(before["confirm-legal-text"]);
        await ReadAsync(_userId, HttpMethod.Post, $"/api/organizations/{_organizationAId}/legal/privacy",
            new { body = new string('p', 80), confirmed = true, basedOnVersion = 0 }, HttpStatusCode.Created);
        Assert.True(Steps(Assert.Single(await ListsAsync(_userId)))["confirm-legal-text"]);
    }

    [Fact]
    public async Task OwnTicks_Dismissal_AndReplay_AreKeptPerAccount()
    {
        var (first, _) = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var (second, _) = await CreateMemberAsync("ComplaintHandler", _organizationAId);

        await SendAsync(AuthorizedRequestAs(first, HttpMethod.Put, $"{Path}/handler/steps/open-queue"),
            new { done = true }, HttpStatusCode.NoContent);
        await SendAsync(AuthorizedRequestAs(first, HttpMethod.Post, $"{Path}/handler/dismiss"),
            expected: HttpStatusCode.NoContent);

        var mine = Assert.Single(await ListsAsync(first));
        Assert.True(mine.GetProperty("dismissed").GetBoolean());
        Assert.True(Steps(mine)["open-queue"]);
        var theirs = Assert.Single(await ListsAsync(second));
        Assert.False(theirs.GetProperty("dismissed").GetBoolean());
        Assert.False(Steps(theirs)["open-queue"]);
        Assert.Equal(first, await Db(db => db.ChecklistProgress.Select(p => p.UserId).SingleAsync(Ct)));

        await SendAsync(AuthorizedRequestAs(first, HttpMethod.Post, $"{Path}/handler/replay"),
            expected: HttpStatusCode.NoContent);
        var replayed = Assert.Single(await ListsAsync(first));
        Assert.False(replayed.GetProperty("dismissed").GetBoolean());
        Assert.False(Steps(replayed)["open-queue"]);
    }

    [Fact]
    public async Task AnotherRolesList_AndAutomaticSteps_CannotBeChanged()
    {
        var (userId, _) = await CreateMemberAsync("ComplaintHandler", _organizationAId);

        await SendAsync(AuthorizedRequestAs(userId, HttpMethod.Post, $"{Path}/organization-admin/dismiss"),
            expected: HttpStatusCode.NotFound);
        await SendAsync(AuthorizedRequestAs(userId, HttpMethod.Put, $"{Path}/platform-admin/steps/check-health"),
            new { done = true }, HttpStatusCode.NotFound);
        await SendAsync(AuthorizedRequestAs(userId, HttpMethod.Put, $"{Path}/handler/steps/reply"),
            new { done = true }, HttpStatusCode.BadRequest);
        Assert.False(await Db(db => db.ChecklistProgress.AnyAsync(Ct)));
    }

    private async Task<JsonElement[]> ListsAsync(int userId) =>
        [.. (await ReadAsync(userId, HttpMethod.Get, Path)).EnumerateArray()];

    private static Dictionary<string, bool> Steps(JsonElement list) => list.GetProperty("steps").EnumerateArray()
        .ToDictionary(s => s.GetProperty("key").GetString()!, s => s.GetProperty("done").GetBoolean());
}

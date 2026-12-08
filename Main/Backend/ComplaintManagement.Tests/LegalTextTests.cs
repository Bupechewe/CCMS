using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ComplaintManagement.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class LegalTextTests(SqlServerFixture sqlServer) : NotificationTestBase(sqlServer)
{
    private const string OwnWording = "## Our terms\nThese are the terms of Tenant A, written and confirmed by its owner.";

    [Fact]
    public async Task PlatformText_IsPublicMarkedDraftAndSaysDataMayBeKeptLongerWhileSuspended()
    {
        foreach (var kind in new[] { "privacy", "terms" })
        {
            using var response = await Client.GetAsync($"/api/public/legal/{kind}", Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
            Assert.True(body.RootElement.GetProperty("isDraft").GetBoolean());
            Assert.Equal("platform:1", body.RootElement.GetProperty("versionKey").GetString());
            Assert.Contains("kept longer", body.RootElement.GetProperty("suspensionNotice").GetString());
        }

        using var unknown = await Client.GetAsync("/api/public/legal/cookies", Ct);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task OwnerAndAdministrator_ReplaceTheTextWithVersions_AndKeepTheSuspensionStatement()
    {
        var path = $"/api/organizations/{_organizationAId}/legal/terms";
        var (adminId, _) = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);

        await ReadAsync(_userId, HttpMethod.Post, path,
            new { body = OwnWording, confirmed = false, basedOnVersion = 0 }, HttpStatusCode.BadRequest);
        await ReadAsync(_userId, HttpMethod.Post, path,
            new { body = OwnWording, confirmed = true, basedOnVersion = 0 }, HttpStatusCode.Created);
        await ReadAsync(adminId, HttpMethod.Post, path,
            new { body = OwnWording + " Amended.", confirmed = true, basedOnVersion = 0 }, HttpStatusCode.Conflict);
        await ReadAsync(adminId, HttpMethod.Post, path,
            new { body = OwnWording + " Amended.", confirmed = true, basedOnVersion = 1 }, HttpStatusCode.Created);

        using var response = await Client.GetAsync($"/api/public/organizations/{_organizationASlug}/legal/terms", Ct);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var root = body.RootElement;
        Assert.False(root.GetProperty("isDraft").GetBoolean());
        Assert.Equal($"org:{_organizationAId}:2", root.GetProperty("versionKey").GetString());
        Assert.EndsWith("Amended.", root.GetProperty("body").GetString());
        Assert.NotEqual(JsonValueKind.Null, root.GetProperty("confirmedOn").ValueKind);
        Assert.Contains("kept longer", root.GetProperty("suspensionNotice").GetString());

        // Privacy was not replaced, and the other organization keeps the platform draft.
        foreach (var url in new[]
        {
            $"/api/public/organizations/{_organizationASlug}/legal/privacy",
            $"/api/public/organizations/{_organizationBSlug}/legal/terms"
        })
        {
            using var other = await Client.GetAsync(url, Ct);
            using var json = JsonDocument.Parse(await other.Content.ReadAsStringAsync(Ct));
            Assert.True(json.RootElement.GetProperty("isDraft").GetBoolean());
        }

        var settings = await ReadAsync(_userId, HttpMethod.Get, $"/api/organizations/{_organizationAId}/legal");
        Assert.Equal(2, settings.GetProperty("history").GetArrayLength());
        Assert.Equal(2, await Db(db => db.OrganizationAuditEvents.CountAsync(e => e.EventType == "LegalTextPublished", Ct)));
    }

    [Theory]
    [InlineData("ComplaintHandler")]
    [InlineData("Member")]
    [InlineData("Complainant")]
    public async Task OtherRoles_AndOtherOrganizations_CannotChangeTheText(string role)
    {
        var (userId, _) = await CreateMemberAsync(role, _organizationAId);
        var publish = new { body = OwnWording, confirmed = true, basedOnVersion = 0 };
        await ReadAsync(userId, HttpMethod.Get, $"/api/organizations/{_organizationAId}/legal", null, HttpStatusCode.Forbidden);
        await ReadAsync(userId, HttpMethod.Post, $"/api/organizations/{_organizationAId}/legal/terms", publish, HttpStatusCode.Forbidden);
        await ReadAsync(_userId, HttpMethod.Post, $"/api/organizations/{_organizationBId}/legal/terms", publish, HttpStatusCode.Forbidden);
    }
}

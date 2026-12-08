using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace ComplaintManagement.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class TermsAcceptanceTests(SqlServerFixture sqlServer) : PlatformTestBase(sqlServer)
{
    private const string OwnWording = "## Our terms\nThese are the terms of Tenant A, written and confirmed by its owner.";

    [Fact]
    public async Task Registration_RequiresTheCurrentTerms_AndRecordsVersionAndTime()
    {
        var email = $"terms-{Guid.NewGuid():N}@example.invalid";
        object Body(string? acceptedTerms) => new
        {
            fullName = "New Person", email, password = AccountPassword, confirmPassword = AccountPassword, acceptedTerms
        };
        foreach (var refused in new[] { null, "platform:0" })
        {
            using var response = await Client.PostAsJsonAsync("/api/auth/register", Body(refused), Ct);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        Assert.False(await Db(db => db.Users.AnyAsync(u => u.Email == email, Ct)));

        var before = DateTime.UtcNow.AddSeconds(-1);
        using var registered = await Client.PostAsJsonAsync("/api/auth/register", Body("platform:1"), Ct);
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        var acceptance = await Db(db => db.TermsAcceptances.AsNoTracking().SingleAsync(
            a => db.Users.Any(u => u.Id == a.UserId && u.Email == email), Ct));
        Assert.Null(acceptance.OrganizationId);
        Assert.Equal(1, acceptance.Version);
        Assert.InRange(acceptance.AcceptedAt, before, DateTime.UtcNow.AddSeconds(1));
    }

    [Theory]
    [InlineData("Owner")]
    [InlineData("OrganizationAdministrator")]
    [InlineData("ComplaintHandler")]
    [InlineData("Member")]
    [InlineData("Complainant")]
    public async Task ANewOrganizationVersion_IsAskedForAtTheNextSignIn_AndBlocksUntilAccepted(string role)
    {
        var (userId, email) = await CreateAccountAsync();
        await AddMembershipAsync(userId, role);
        var earlier = await SignInAsync(email);
        Assert.False(TermsRequired(earlier));

        await PublishTermsAsync(0);

        // A session that was already signed in carries on, also after renewing.
        var renewed = await RefreshedAsync(earlier.Refresh);
        Assert.False(TermsRequired(renewed));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(renewed.Access, "/api/me/complaints"));

        var next = await SignInAsync(email);
        Assert.True(TermsRequired(next));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(next.Access, "/api/me/complaints"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(next.Access, "/api/me"));
        var key = $"org:{_organizationAId}:1";
        var pending = await GetJsonAsync(next.Access, "/api/me/terms");
        Assert.Equal(key, Assert.Single(pending.EnumerateArray().ToArray()).GetProperty("versionKey").GetString());

        Assert.Equal(HttpStatusCode.Conflict, await AcceptAsync(next.Access, $"org:{_organizationAId}:9"));
        Assert.Equal(HttpStatusCode.NoContent, await AcceptAsync(next.Access, key));
        Assert.Equal(HttpStatusCode.NoContent, await AcceptAsync(next.Access, key));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(next.Access, "/api/me/complaints"));
        Assert.False(TermsRequired(await SignInAsync(email)));
        Assert.Equal(1, await Db(db => db.TermsAcceptances.CountAsync(
            a => a.UserId == userId && a.OrganizationId == _organizationAId && a.Version == 1, Ct)));

        await PublishTermsAsync(1);
        Assert.True(TermsRequired(await SignInAsync(email)));
    }

    [Fact]
    public async Task AnAccountThatNeverAccepted_IsAskedForThePlatformTerms_AndPlatformAdminsToo()
    {
        var (userId, email) = await CreateAccountAsync();
        var (adminId, adminEmail) = await CreateAdminAsync();
        await Db(db => db.TermsAcceptances.Where(a => a.UserId == userId || a.UserId == adminId).ExecuteDeleteAsync(Ct));

        foreach (var (address, path) in new[] { (email, "/api/me/complaints"), (adminEmail, "/api/admin/accounts") })
        {
            var session = await SignInAsync(address);
            Assert.True(TermsRequired(session));
            Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(session.Access, path));
            Assert.Equal(HttpStatusCode.NoContent, await AcceptAsync(session.Access, "platform:1"));
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(session.Access, path));
        }
    }

    [Theory]
    [InlineData("anonymous")]
    [InlineData("guest")]
    [InlineData("registered")]
    public async Task ThePublicForm_RequiresTheOrganizationsTerms_AndRecordsThemWithTheComplaint(string mode)
    {
        await Db(db => db.Organizations.Where(o => o.Id == _organizationAId).ExecuteUpdateAsync(set => set
            .SetProperty(o => o.AllowAnonymousSubmissions, true).SetProperty(o => o.AllowGuestSubmissions, true), Ct));
        await PublishTermsAsync(0);

        var path = $"/api/public/organizations/{_organizationASlug}";
        using var options = await Client.GetAsync(path + "/submission-options", Ct);
        using var optionsBody = JsonDocument.Parse(await options.Content.ReadAsStringAsync(Ct));
        var current = optionsBody.RootElement.GetProperty("termsVersion").GetString();
        Assert.Equal($"org:{_organizationAId}:1", current);

        async Task<HttpResponseMessage> Submit(string? acceptedTerms)
        {
            var request = mode == "registered"
                ? AuthorizedRequest(HttpMethod.Post, path + "/complaints")
                : new HttpRequestMessage(HttpMethod.Post, path + "/complaints");
            request.Content = JsonContent.Create(new
            {
                subject = "Terms", description = "Details", submissionMode = mode, acceptedTerms,
                guestName = mode == "guest" ? "Visitor" : null,
                guestEmail = mode == "guest" ? "visitor@example.invalid" : null
            });
            return await Client.SendAsync(request, Ct);
        }

        using var missing = await Submit(null);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        using var stale = await Submit("platform:1");
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using var accepted = await Submit(current);
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);

        var complaint = await Db(db => db.Complaints.AsNoTracking().SingleAsync(c => c.Subject == "Terms", Ct));
        Assert.Equal(current, complaint.TermsVersion);
        Assert.NotNull(complaint.TermsAcceptedAt);
        Assert.Equal(mode == "anonymous", complaint.IsAnonymous);
    }

    private Task AddMembershipAsync(int userId, string role) => Db(async db =>
    {
        db.OrganizationMemberships.Add(new() { OrganizationId = _organizationAId, UserId = userId, Role = role, IsActive = true });
        return await db.SaveChangesAsync(Ct);
    });

    private async Task PublishTermsAsync(int basedOnVersion)
    {
        // Sign-in times are recorded to the millisecond, so a publication must be later than the last one.
        await Task.Delay(20, Ct);
        await ReadAsync(_userId, HttpMethod.Post, $"/api/organizations/{_organizationAId}/legal/terms",
            new { body = OwnWording, confirmed = true, basedOnVersion }, HttpStatusCode.Created);
        await Task.Delay(20, Ct);
    }

    private static bool TermsRequired(BrowserSession session)
    {
        using var body = JsonDocument.Parse(session.Body);
        return body.RootElement.GetProperty("user").GetProperty("termsAcceptanceRequired").GetBoolean();
    }

    private async Task<HttpResponseMessage> SendWithAsync(string access, HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await Client.SendAsync(request, Ct);
    }

    private async Task<HttpStatusCode> StatusAsync(string access, string path)
    {
        using var response = await SendWithAsync(access, HttpMethod.Get, path);
        return response.StatusCode;
    }

    private async Task<JsonElement> GetJsonAsync(string access, string path)
    {
        using var response = await SendWithAsync(access, HttpMethod.Get, path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task<HttpStatusCode> AcceptAsync(string access, string key)
    {
        using var response = await SendWithAsync(access, HttpMethod.Post, "/api/me/terms/accept", new { versionKeys = new[] { key } });
        return response.StatusCode;
    }
}

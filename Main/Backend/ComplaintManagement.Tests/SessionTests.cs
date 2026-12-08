using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Services.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ComplaintManagement.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class SessionTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    private static readonly DateTimeOffset LusakaMorning = new(2026, 3, 1, 8, 0, 0, TimeSpan.FromHours(2));

    [Fact]
    public async Task SignIn_PutsTheRefreshTokenInAProtectedCookie_AndKeepsOnlyItsHash()
    {
        var (userId, email) = await CreateAccountAsync();
        var session = await SignInAsync(email);

        var cookie = session.SetCookie.ToLowerInvariant();
        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains("path=/api/auth/refresh", cookie);
        Assert.DoesNotContain(session.Refresh, session.Body);

        var stored = await WithDbAsync(db => db.RefreshTokens.SingleAsync(t => t.UserId == userId));
        Assert.Equal(64, stored.TokenHash.Length);
        Assert.DoesNotContain(session.Refresh, stored.TokenHash);
        Assert.DoesNotContain(session.Refresh, ReadLog());
    }

    [Fact]
    public async Task Refresh_RotatesTheToken_AndTheNewAccessTokenWorks()
    {
        var (_, email) = await CreateAccountAsync();
        var first = await SignInAsync(email);

        var second = await RefreshedAsync(first.Refresh);

        Assert.NotEqual(first.Refresh, second.Refresh);
        Assert.NotEqual(first.Access, second.Access);
        Assert.Equal(HttpStatusCode.OK, await MeAsync(second.Access));
        var third = await RefreshedAsync(second.Refresh);
        Assert.Equal(HttpStatusCode.OK, await MeAsync(third.Access));
    }

    [Fact]
    public async Task UsingAReplacedToken_EndsTheWholeSession_AndIsAudited()
    {
        var (userId, email) = await CreateAccountAsync();
        var stolen = await SignInAsync(email);
        var otherDevice = await SignInAsync(email);
        var current = await RefreshedAsync(stolen.Refresh);

        using (var reuse = await RefreshAsync(stolen.Refresh))
            Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);

        // The replacement and its access token are dead at once; the person's other sign-in is not affected.
        using (var replacement = await RefreshAsync(current.Refresh))
            Assert.Equal(HttpStatusCode.Unauthorized, replacement.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(current.Access));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(otherDevice.Access));
        await RefreshedAsync(otherDevice.Refresh);

        Assert.Equal(1, await WithDbAsync(db => db.AccountAuditEvents.CountAsync(a =>
            a.UserId == userId && a.EventType == AccountAuditEventTypes.SessionReuseDetected)));
        var log = ReadLog();
        Assert.Contains("A used refresh token was presented again", log);
        Assert.DoesNotContain(stolen.Refresh, log);
        Assert.DoesNotContain(current.Refresh, log);
    }

    [Theory]
    [InlineData(null, null, null, HttpStatusCode.Forbidden)]                                      // no header
    [InlineData("1", "cross-site", "https://attacker.example.invalid", HttpStatusCode.Forbidden)]
    [InlineData("1", null, "https://attacker.example.invalid", HttpStatusCode.Forbidden)]
    [InlineData("1", "same-site", "https://other.example.invalid", HttpStatusCode.Forbidden)]
    [InlineData("1", "cross-site", "https://frontend.example.invalid", HttpStatusCode.Forbidden)]
    [InlineData("1", "same-origin", "https://frontend.example.invalid", HttpStatusCode.OK)]
    [InlineData("1", null, "https://frontend.example.invalid", HttpStatusCode.OK)]
    [InlineData("1", null, null, HttpStatusCode.OK)]
    public async Task Refresh_RefusesRequestsFromOtherSites(
        string? header, string? fetchSite, string? origin, HttpStatusCode expected)
    {
        var (_, email) = await CreateAccountAsync();
        var session = await SignInAsync(email);

        using var response = await RefreshAsync(session.Refresh, header, fetchSite, origin);

        Assert.Equal(expected, response.StatusCode);
        if (expected == HttpStatusCode.Forbidden)
        {
            // A refused forgery neither spends the token nor removes the cookie.
            Assert.False(response.Headers.Contains("Set-Cookie"));
            await RefreshedAsync(session.Refresh);
        }
    }

    [Theory]
    [InlineData("not-a-token")]
    [InlineData("")]
    public async Task Refresh_WithoutAUsableToken_IsRefused(string token)
    {
        using var response = await RefreshAsync(token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task SignOutOfAllDevices_RevokesEveryToken_AtOnce()
    {
        var (userId, email) = await CreateAccountAsync();
        var laptop = await SignInAsync(email);
        var phone = await SignInAsync(email);

        using (var revoke = Bearer(HttpMethod.Post, "/api/me/sessions/revoke", laptop.Access))
        using (var response = await Client.SendAsync(revoke))
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Contains("ccms_refresh=;", Assert.Single(response.Headers.GetValues("Set-Cookie")));
        }

        foreach (var session in new[] { laptop, phone })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(session.Access));
            using var refresh = await RefreshAsync(session.Refresh);
            Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        }

        Assert.False(await WithDbAsync(db => db.RefreshTokens.AnyAsync(t => t.UserId == userId && t.RevokedAt == null)));
    }

    [Fact]
    public async Task ChangingOrResettingThePassword_EndsEverySession()
    {
        var (userId, email) = await CreateAccountAsync();
        var session = await SignInAsync(email);
        using (var change = Bearer(HttpMethod.Post, "/api/me/password", session.Access))
        {
            change.Content = JsonContent.Create(new { currentPassword = AccountPassword, newPassword = "Changed1!" });
            using var response = await Client.SendAsync(change);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        using (var refresh = await RefreshAsync(session.Refresh))
            Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);

        var second = await SignInAsync(email, "Changed1!");
        using (await Client.PostAsJsonAsync("/api/auth/forgot-password", new { email })) { }
        var code = ExtractCode(_emailService.LastHtmlBody);
        using (var reset = await Client.PostAsJsonAsync("/api/auth/reset-password",
            new { email, code, newPassword = "Again111!", confirmPassword = "Again111!" }))
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

        using var afterReset = await RefreshAsync(second.Refresh);
        Assert.Equal(HttpStatusCode.Unauthorized, afterReset.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(second.Access));
        Assert.False(await WithDbAsync(db => db.RefreshTokens.AnyAsync(t => t.UserId == userId && t.RevokedAt == null)));
    }

    [Fact]
    public async Task AnInactiveAccount_CannotRefresh()
    {
        var (userId, email) = await CreateAccountAsync();
        var session = await SignInAsync(email);
        await WithDbAsync(db => db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.IsActive, false)));

        using var refresh = await RefreshAsync(session.Refresh);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [Theory]
    [InlineData(-1, HttpStatusCode.OK)]
    [InlineData(1, HttpStatusCode.Unauthorized)]
    public async Task AnUnusedSession_LastsSevenDays(int secondsFromTheEnd, HttpStatusCode expected)
    {
        var (_, email) = await CreateAccountAsync();
        _clock.Freeze(LusakaMorning);
        var session = await SignInAsync(email);

        _clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromSeconds(secondsFromTheEnd));
        using var response = await RefreshAsync(session.Refresh);
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task RefreshingKeepsASessionAlive_ButNotPastThirtyDays()
    {
        var (_, email) = await CreateAccountAsync();
        _clock.Freeze(LusakaMorning);
        var session = await SignInAsync(email);
        for (var day = 6; day <= 24; day += 6)
        {
            _clock.Advance(TimeSpan.FromDays(6));
            session = await RefreshedAsync(session.Refresh);
        }

        _clock.Advance(TimeSpan.FromDays(6) - TimeSpan.FromSeconds(1));   // one second short of day 30
        session = await RefreshedAsync(session.Refresh);
        _clock.Advance(TimeSpan.FromSeconds(2));
        using var tooOld = await RefreshAsync(session.Refresh);
        Assert.Equal(HttpStatusCode.Unauthorized, tooOld.StatusCode);
    }

    [Fact]
    public async Task Cleanup_RemovesOnlySessionsAndCodesThatCanNoLongerBeUsed()
    {
        var (userId, email) = await CreateAccountAsync();
        _clock.Freeze(LusakaMorning);
        var old = await SignInAsync(email);
        _clock.Advance(TimeSpan.FromDays(5));
        var alive = await SignInAsync(email);
        alive = await RefreshedAsync(alive.Refresh);
        _clock.Advance(TimeSpan.FromDays(3));

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
            var removed = await AccountCleanup.DeleteExpiredAsync(db, _clock.GetUtcNow().UtcDateTime, default);
            Assert.Equal(1, removed.Sessions);
        }

        // The used token of the living family is kept, so that a copy of it is still recognised.
        Assert.Equal(2, await WithDbAsync(db => db.RefreshTokens.CountAsync(t => t.UserId == userId)));
        await RefreshedAsync(alive.Refresh);
        using var expired = await RefreshAsync(old.Refresh);
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
    }

    [Fact]
    public async Task Refresh_AllowsOneHundredAndTwentyPerAddressPerMinute()
    {
        for (var attempt = 1; attempt <= 120; attempt++)
        {
            using var response = await RefreshAsync("unknown");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using var next = await RefreshAsync("unknown");
        Assert.Equal(HttpStatusCode.TooManyRequests, next.StatusCode);
    }

    private static HttpRequestMessage Bearer(HttpMethod method, string path, string accessToken)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    private async Task<HttpStatusCode> MeAsync(string accessToken)
    {
        using var request = Bearer(HttpMethod.Get, "/api/me", accessToken);
        using var response = await Client.SendAsync(request);
        return response.StatusCode;
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ComplaintManagement.Application.Services.Accounts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ComplaintManagement.Tests;

/// <summary>Every approved account security number, at its exact edges.</summary>
[Collection(SqlServerCollection.Name)]
public sealed class AccountSecurityTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    private const string WrongPassword = "Mistaken1!";

    /// <summary>23:50 on 31 December in Lusaka, so that a code lives across midnight and the new year.</summary>
    private static readonly DateTimeOffset LusakaNewYearsEve = new(2026, 12, 31, 23, 50, 0,
        TimeZoneInfo.FindSystemTimeZoneById("Africa/Lusaka").GetUtcOffset(new DateTime(2026, 12, 31)));

    [Theory]
    [InlineData("Abcde1!", HttpStatusCode.BadRequest)]      // seven characters
    [InlineData("Abcdef1!", HttpStatusCode.Created)]        // eight
    [InlineData("abcdefg1!", HttpStatusCode.BadRequest)]    // no uppercase letter
    [InlineData("ABCDEFG1!", HttpStatusCode.BadRequest)]    // no lowercase letter
    [InlineData("Abcdefgh!", HttpStatusCode.BadRequest)]    // no number
    [InlineData("Abcdefg12", HttpStatusCode.BadRequest)]    // no symbol
    public async Task Passwords_NeedEightCharacters_AndTheSameMixAsBefore(string password, HttpStatusCode expected)
    {
        using var response = await Client.PostAsJsonAsync("/api/auth/register", new
        {
            fullName = "Policy Person", email = $"policy-{Guid.NewGuid():N}@example.invalid",
            acceptedTerms = "platform:1", password, confirmPassword = password
        });
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task FifthWrongPassword_LocksForFiveMinutes_AndTheSixthTryStaysLocked()
    {
        var (userId, email) = await CreateAccountAsync();
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            using var wrong = await Login(email, WrongPassword);
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }

        var before = DateTimeOffset.UtcNow;
        using (var fifth = await Login(email, WrongPassword))
        {
            Assert.Equal(HttpStatusCode.Locked, fifth.StatusCode);
            var body = await fifth.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("account_locked", body.GetProperty("code").GetString());
            Assert.InRange(body.GetProperty("retryAfterSeconds").GetInt32(), 290, 300);
            Assert.Contains("5 minutes", body.GetProperty("message").GetString());
        }

        var until = await WithDbAsync(db => db.Users.Where(u => u.Id == userId).Select(u => u.LockoutEnd).SingleAsync());
        Assert.InRange(until!.Value, before.AddMinutes(5).AddSeconds(-2), DateTimeOffset.UtcNow.AddMinutes(5));

        using (var sixth = await Login(email, AccountPassword))
            Assert.Equal(HttpStatusCode.Locked, sixth.StatusCode);

        Assert.Equal(1, await WithDbAsync(db => db.AccountAuditEvents.CountAsync(a =>
            a.UserId == userId && a.EventType == AccountAuditEventTypes.AccountLockedOut)));
        Assert.Contains("was locked after repeated failed", ReadLog());

        // Once the five minutes are over, the right password works again.
        await WithDbAsync(db => db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.LockoutEnd, DateTimeOffset.UtcNow.AddSeconds(-1))));
        using var after = await Login(email, AccountPassword);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }

    [Fact]
    public async Task SuccessfulSignIn_ResetsTheCountOfWrongTries()
    {
        var (_, email) = await CreateAccountAsync();
        for (var attempt = 1; attempt <= 4; attempt++) (await Login(email, WrongPassword)).Dispose();
        using (var right = await Login(email, AccountPassword)) Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            using var wrong = await Login(email, WrongPassword);
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }
    }

    [Fact]
    public async Task WrongPassword_And_UnknownEmail_LookTheSame()
    {
        var (_, email) = await CreateAccountAsync();
        using var wrong = await Login(email, WrongPassword);
        using var unknown = await Login("nobody@example.invalid", WrongPassword);
        Assert.Equal(await ComparableAsync(unknown), await ComparableAsync(wrong));
    }

    [Fact]
    public async Task SignIn_AllowsTenTriesPerIdentifierPerMinute_IncludingUnknownOnes()
    {
        for (var attempt = 1; attempt <= 10; attempt++)
        {
            // Capitals and spaces do not make a new identifier.
            using var response = await Login(attempt % 2 == 0 ? "Ghost@example.invalid" : " ghost@example.invalid ", WrongPassword);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using var eleventh = await Login("GHOST@example.invalid", WrongPassword);
        Assert.Equal(HttpStatusCode.TooManyRequests, eleventh.StatusCode);
        Assert.True(eleventh.Headers.Contains("Retry-After"));
        using var other = await Login("someone-else@example.invalid", WrongPassword);
        Assert.Equal(HttpStatusCode.Unauthorized, other.StatusCode);
    }

    [Fact]
    public async Task SignIn_AllowsSixtyTriesPerAddressPerMinute()
    {
        for (var attempt = 1; attempt <= 60; attempt++)
        {
            using var response = await Login($"visitor-{attempt}@example.invalid", WrongPassword);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using var next = await Login("visitor-61@example.invalid", WrongPassword);
        Assert.Equal(HttpStatusCode.TooManyRequests, next.StatusCode);
    }

    [Theory]
    [InlineData("/api/auth/forgot-password")]
    [InlineData("/api/auth/resend-verification")]
    public async Task CodeRequests_AllowTenPerAddressPerMinute(string path)
    {
        for (var attempt = 1; attempt <= 10; attempt++)
        {
            using var response = await Client.PostAsJsonAsync(path, new { email = "nobody@example.invalid" });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using var eleventh = await Client.PostAsJsonAsync(path, new { email = "nobody@example.invalid" });
        Assert.Equal(HttpStatusCode.TooManyRequests, eleventh.StatusCode);
    }

    [Fact]
    public async Task CodeChecks_AllowTenPerAddressPerMinute()
    {
        for (var attempt = 1; attempt <= 10; attempt++)
        {
            using var response = await Reset("nobody@example.invalid", "123456");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var eleventh = await Reset("nobody@example.invalid", "123456");
        Assert.Equal(HttpStatusCode.TooManyRequests, eleventh.StatusCode);
    }

    [Fact]
    public async Task BehindATrustedProxy_EachClientAddressHasItsOwnLimit()
    {
        await using var factory = Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ForwardedHeaders:KnownProxies:0"] = "10.0.0.1" }));
            builder.ConfigureTestServices(services => services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter>(new ProxyPeer()));
        });
        using var client = factory.CreateClient();
        async Task<HttpStatusCode> Ask(string clientAddress)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/forgot-password")
            {
                Content = JsonContent.Create(new { email = "nobody@example.invalid" })
            };
            request.Headers.Add("X-Forwarded-For", clientAddress);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }

        for (var attempt = 1; attempt <= 10; attempt++) Assert.Equal(HttpStatusCode.OK, await Ask("203.0.113.1"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await Ask("203.0.113.1"));
        Assert.Equal(HttpStatusCode.OK, await Ask("203.0.113.2"));
    }

    [Fact]
    public async Task ComplaintSearch_AllowsSixtyPerSignedInPersonPerMinute()
    {
        var path = $"/api/organizations/{_organizationAId}/work-queue";
        async Task<HttpStatusCode> Get(int userId, string query)
        {
            using var request = AuthorizedRequestAs(userId, HttpMethod.Get, path + query);
            using var response = await Client.SendAsync(request);
            return response.StatusCode;
        }

        for (var attempt = 1; attempt <= 60; attempt++) Assert.Equal(HttpStatusCode.OK, await Get(_userId, "?search=tenant"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await Get(_userId, "?search=tenant"));
        // Opening the list without searching is not a search, and a colleague has their own allowance.
        Assert.Equal(HttpStatusCode.OK, await Get(_userId, string.Empty));
        var colleague = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        Assert.Equal(HttpStatusCode.OK, await Get(colleague.UserId, "?search=tenant"));
    }

    [Theory]
    [InlineData(19 * 60 + 59, HttpStatusCode.OK)]
    [InlineData(20 * 60 + 1, HttpStatusCode.BadRequest)]
    public async Task ResetCode_ExpiresAfterTwentyMinutes(int secondsLater, HttpStatusCode expected)
    {
        var (_, email) = await CreateAccountAsync();
        _clock.Freeze(LusakaNewYearsEve);
        using (await Forgot(email)) { }
        var code = ExtractCode(_emailService.LastHtmlBody);

        _clock.Advance(TimeSpan.FromSeconds(secondsLater));
        using var response = await Reset(email, code);
        Assert.Equal(expected, response.StatusCode);
    }

    [Theory]
    [InlineData(4, HttpStatusCode.OK)]
    [InlineData(5, HttpStatusCode.BadRequest)]
    public async Task ResetCode_IsVoidAfterFiveWrongTries_WithoutLockingTheAccount(int wrongTries, HttpStatusCode expected)
    {
        var (_, email) = await CreateAccountAsync();
        using (await Forgot(email)) { }
        var code = ExtractCode(_emailService.LastHtmlBody);

        for (var attempt = 1; attempt <= wrongTries; attempt++)
        {
            using var wrong = await Reset(email, WrongCode(code));
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        }

        using var right = await Reset(email, code);
        Assert.Equal(expected, right.StatusCode);
        using var signIn = await Login(email, expected == HttpStatusCode.OK ? "Changed1!" : AccountPassword);
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
    }

    [Fact]
    public async Task ResetCode_CanBeSentAgainOnlyAfterSixtySeconds_AndTheNewOneReplacesTheOld()
    {
        var (_, email) = await CreateAccountAsync();
        _clock.Freeze(LusakaNewYearsEve);
        using var first = await Forgot(email);
        var oldCode = ExtractCode(_emailService.LastHtmlBody);

        _clock.Advance(TimeSpan.FromSeconds(59));
        using var early = await Forgot(email);
        Assert.Equal(1, _emailService.SuccessfulSendCount);
        Assert.Equal(await ComparableAsync(first), await ComparableAsync(early));

        _clock.Advance(TimeSpan.FromSeconds(1));
        using (await Forgot(email)) { }
        Assert.Equal(2, _emailService.SuccessfulSendCount);
        var newCode = ExtractCode(_emailService.LastHtmlBody);

        if (oldCode != newCode)
        {
            using var stale = await Reset(email, oldCode);
            Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        }

        using var current = await Reset(email, newCode);
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
    }

    [Fact]
    public async Task ASuccessfulReset_ClearsALock()
    {
        var (_, email) = await CreateAccountAsync();
        for (var attempt = 1; attempt <= 5; attempt++) (await Login(email, WrongPassword)).Dispose();
        using (await Forgot(email)) { }
        using (var reset = await Reset(email, ExtractCode(_emailService.LastHtmlBody)))
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        using var signIn = await Login(email, "Changed1!");
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
    }

    [Fact]
    public async Task ChangingThePassword_CountsWrongCurrentPasswordsTowardsTheLock()
    {
        var (userId, _) = await CreateAccountAsync();
        HttpStatusCode last = default;
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            using var request = AuthorizedRequestAs(userId, HttpMethod.Post, "/api/me/password");
            request.Content = JsonContent.Create(new { currentPassword = WrongPassword, newPassword = "Changed1!" });
            using var response = await Client.SendAsync(request);
            last = response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.Locked, last);
    }

    private Task<HttpResponseMessage> Login(string email, string password) =>
        Client.PostAsJsonAsync("/api/auth/login", new { email, password });

    private Task<HttpResponseMessage> Forgot(string email) =>
        Client.PostAsJsonAsync("/api/auth/forgot-password", new { email });

    private Task<HttpResponseMessage> Reset(string email, string code, string newPassword = "Changed1!") =>
        Client.PostAsJsonAsync("/api/auth/reset-password", new { email, code, newPassword, confirmPassword = newPassword });

    private sealed class ProxyPeer : Microsoft.AspNetCore.Hosting.IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((http, following) =>
            {
                http.Connection.RemoteIpAddress = IPAddress.Parse("10.0.0.1");
                return following(http);
            });
            next(app);
        };
    }
}

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.DataProtection;
using ComplaintManagement.Application.Exceptions;
using ComplaintManagement.Api.Errors;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ComplaintManagement.Application.Services.Accounts;
using ComplaintManagement.Application.Services.Idempotency;
using ComplaintManagement.Domain.Entities;
using ComplaintManagement.Infrastructure.Data;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ComplaintManagement.Tests;

// Errors, correlation IDs, client error reports, health and response protection.
[Collection(SqlServerCollection.Name)]
public sealed class ErrorHealthAndProtectionTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    private const string CorrelationHeader = "X-Correlation-ID";

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static string Reference(HttpResponseMessage response) =>
        Assert.Single(response.Headers.GetValues(CorrelationHeader));

    [Fact]
    public async Task ValidationError_HasCodeMessageFieldErrorsAndReference()
    {
        using var response = await Client.PostAsJsonAsync(
            $"/api/public/organizations/{_organizationASlug}/complaints", new { subject = "", description = "" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await Json(response);
        Assert.Equal(400, body.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("code").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("message").GetString()));
        Assert.NotEmpty(body.GetProperty("errors").EnumerateObject());
        Assert.Equal(Reference(response), body.GetProperty("errorReference").GetString());
    }

    [Theory]
    [InlineData("/api/me", HttpStatusCode.Unauthorized)]
    [InlineData("/api/no-such-route", HttpStatusCode.NotFound)]
    public async Task FrameworkErrors_UseTheSameShape(string path, HttpStatusCode expected)
    {
        using var response = await Client.GetAsync(path);

        Assert.Equal(expected, response.StatusCode);
        var body = await Json(response);
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("code").GetString()));
        Assert.Equal(Reference(response), body.GetProperty("errorReference").GetString());
    }

    [Fact]
    public async Task UnexpectedError_ReturnsOnlyAReference_AndLogsNoExceptionMessage()
    {
        _claimsTransformation.ThrowOnTransform = true;
        using var request = AuthorizedRequest(HttpMethod.Get, "/api/me");
        using var response = await Client.SendAsync(request);
        _claimsTransformation.ThrowOnTransform = false;

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(FaultInjectingClaimsTransformation.SecretMarker, text);
        Assert.DoesNotContain("InvalidOperationException", text);
        var reference = (await Json(response)).GetProperty("errorReference").GetString()!;
        var log = ReadLog();
        Assert.Contains(reference, log);
        Assert.Contains("InvalidOperationException", log);
        Assert.DoesNotContain(FaultInjectingClaimsTransformation.SecretMarker, log);
    }

    [Fact]
    public async Task CustomExceptions_MapToTheirStatusAndCode()
    {
        (AppException Exception, int Status)[] cases =
        [
            (new NotFoundException("Missing."), 404),
            (new ForbiddenException("Not yours."), 403),
            (new ConflictException("Changed."), 409),
            (new BusinessRuleException("Not allowed now."), 400),
            (new RequestValidationException(new Dictionary<string, string[]> { ["name"] = ["Required."] }), 400)
        ];
        var handler = ActivatorUtilities.CreateInstance<ApiExceptionHandler>(Factory.Services);

        foreach (var (exception, status) in cases)
        {
            using var scope = Factory.Services.CreateScope();
            var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            using var body = new MemoryStream();
            http.Response.Body = body;

            Assert.True(await handler.TryHandleAsync(http, exception, TestContext.Current.CancellationToken));

            Assert.Equal(status, http.Response.StatusCode);
            using var document = JsonDocument.Parse(body.ToArray());
            Assert.Equal(exception.Code, document.RootElement.GetProperty("code").GetString());
            Assert.Equal(exception.Message, document.RootElement.GetProperty("message").GetString());
        }
    }

    [Theory]
    [InlineData("Database")]
    [InlineData("Folder")]
    public async Task EncryptionKeys_AreKeptInTheConfiguredStore_AndSurviveARestart(string store)
    {
        var folder = Path.Combine(_logRoot, "keys");
        WebApplicationFactory<Program> Host() => Factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["DataProtection:KeyStore"] = store, ["DataProtection:KeyPath"] = folder })));

        string protectedText;
        await using (var first = Host())
            protectedText = first.Services.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("test").Protect("kept");
        await using var second = Host();

        Assert.Equal("kept", second.Services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("test").Unprotect(protectedText));
        if (store == "Folder")
            Assert.NotEmpty(Directory.GetFiles(folder, "key-*.xml"));
        else
        {
            using var scope = second.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            Assert.True(await db.DataProtectionKeys.AnyAsync(TestContext.Current.CancellationToken));
        }
    }

    [Fact]
    public async Task CorrelationId_KeepsASafeValueAndReplacesAnUnsafeOne()
    {
        using var safe = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        safe.Headers.Add(CorrelationHeader, "caller-reference-12345");
        using var safeResponse = await Client.SendAsync(safe);
        Assert.Equal("caller-reference-12345", Reference(safeResponse));
        Assert.Contains("caller-reference-12345", ReadLog());

        using var unsafeRequest = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        unsafeRequest.Headers.Add(CorrelationHeader, "bad value <script>");
        using var unsafeResponse = await Client.SendAsync(unsafeRequest);
        Assert.NotEqual("bad value <script>", Reference(unsafeResponse));
        Assert.DoesNotContain("<script>", ReadLog());
    }

    [Fact]
    public async Task ClientErrorReport_IsScrubbed_SizeLimited_AndStrict()
    {
        using var accepted = await Client.PostAsJsonAsync("/api/client-errors", new
        {
            message = "Render failed for jane.doe@example.com token=abcdefghijklmnopqrstuvwxyz0123456789",
            route = "/dashboard",
            build = "test-build",
            correlationId = "client-reference-1"
        });
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        var log = ReadLog();
        Assert.Contains("Render failed", log);
        Assert.Contains("client-reference-1", log);
        Assert.DoesNotContain("jane.doe@example.com", log);
        Assert.DoesNotContain("abcdefghijklmnopqrstuvwxyz0123456789", log);

        using var extraField = await Client.PostAsJsonAsync("/api/client-errors",
            new { message = "x", password = "should-not-be-accepted" });
        Assert.Equal(HttpStatusCode.BadRequest, extraField.StatusCode);
        Assert.DoesNotContain("should-not-be-accepted", ReadLog());

        using var large = await Client.PostAsJsonAsync("/api/client-errors", new { message = new string('a', 5000) });
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, large.StatusCode);
    }

    [Fact]
    public async Task Health_SaysOnlyHealthyOrUnhealthy()
    {
        using var healthy = await Client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, healthy.StatusCode);
        Assert.Equal("""{"status":"Healthy"}""", await healthy.Content.ReadAsStringAsync());

        // A file where the storage folder should be makes the storage unwritable.
        Directory.Delete(_storageRoot, recursive: true);
        await File.WriteAllTextAsync(_storageRoot, "not a folder", TestContext.Current.CancellationToken);
        try
        {
            using var unhealthy = await Client.GetAsync("/api/health");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unhealthy.StatusCode);
            Assert.Equal("""{"status":"Unhealthy"}""", await unhealthy.Content.ReadAsStringAsync());
            Assert.Contains("attachment-storage", ReadLog());
        }
        finally
        {
            File.Delete(_storageRoot);
        }
    }

    [Fact]
    public async Task SecurityHeaders_AreSet_AndHstsIsProductionOnly()
    {
        using var response = await Client.GetAsync("/api/health");

        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.True(response.Headers.Contains("Permissions-Policy"));
        Assert.Contains("frame-ancestors 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.False(response.Headers.Contains("Strict-Transport-Security"));

        // Signed-in answers that hold complaint contents are never kept by a browser or a proxy.
        using var list = await Client.SendAsync(
            AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationAId}/complaints"));
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.True(list.Headers.CacheControl is { Private: true, NoStore: true });
        Assert.False(_factory!.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.AddServerHeader);
    }

    [Fact]
    public async Task Compression_AppliesToOrdinaryResponses_ButNotToSecretBearingOnes()
    {
        static HttpRequestMessage Compressed(HttpRequestMessage request)
        {
            request.Headers.Add("Accept-Encoding", "br");
            return request;
        }

        using var list = await Client.SendAsync(Compressed(
            AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationAId}/complaints")));
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(["br"], list.Content.Headers.ContentEncoding);

        var login = Compressed(new HttpRequestMessage(HttpMethod.Post, "/api/auth/login"));
        login.Content = JsonContent.Create(new { email = "nobody@example.invalid", password = "Wrong-password-1!" });
        using var signIn = await Client.SendAsync(login);
        Assert.Empty(signIn.Content.Headers.ContentEncoding);

        var submit = Compressed(new HttpRequestMessage(HttpMethod.Post,
            $"/api/public/organizations/{_organizationASlug}/complaints"));
        submit.Content = JsonContent.Create(new { subject = "", description = "" });
        using var submitted = await Client.SendAsync(submit);
        Assert.Empty(submitted.Content.Headers.ContentEncoding);
    }

    [Theory]
    [InlineData("10.0.0.1", "10.0.0.1", "203.0.113.9")]
    [InlineData("10.0.0.1", "10.0.0.2", "10.0.0.2")]
    [InlineData(null, "10.0.0.1", "10.0.0.1")]
    public async Task ForwardedAddress_IsUsedOnlyFromAConfiguredProxy(string? trusted, string peer, string expected)
    {
        await using var factory = Factory.WithWebHostBuilder(builder =>
        {
            if (trusted is not null)
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                    new Dictionary<string, string?> { ["ForwardedHeaders:KnownProxies:0"] = trusted }));
            builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter>(new PeerAddress(peer)));
        });
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login");
        request.Headers.Add("X-Forwarded-For", "203.0.113.9");
        request.Content = JsonContent.Create(new { email = "nobody@example.invalid", password = "Wrong-password-1!" });
        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var audit = await db.AccountAuditEvents.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(expected, audit.IpAddress);
    }

    /// <summary>The test server has no network peer, so one is supplied before the application's pipeline.</summary>
    private sealed class PeerAddress(string address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((http, following) =>
            {
                http.Connection.RemoteIpAddress = IPAddress.Parse(address);
                return following(http);
            });
            next(app);
        };
    }
}

[Collection(SqlServerCollection.Name)]
public sealed class RetrySafetyTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    private const string KeyHeader = "Idempotency-Key";
    private const string ReplayedHeader = "Idempotency-Replayed";

    private static string NewKey() => Guid.NewGuid().ToString();

    private string ComplaintsPath => $"/api/organizations/{_organizationAId}/complaints";

    private HttpRequestMessage Submit(string key, string subject = "Broken pipe", int? userId = null)
    {
        var request = AuthorizedRequestAs(userId ?? _userId, HttpMethod.Post, ComplaintsPath);
        request.Headers.Add(KeyHeader, key);
        request.Content = JsonContent.Create(new { subject, description = "Water in the corridor" });
        return request;
    }

    private async Task<T> Db<T>(Func<ComplaintDbContext, Task<T>> read)
    {
        using var scope = Factory.Services.CreateScope();
        return await read(scope.ServiceProvider.GetRequiredService<ComplaintDbContext>());
    }

    private Task<int> CountComplaints(string subject) => Db(db => db.Complaints.CountAsync(c => c.Subject == subject));

    private async Task<(HttpStatusCode Status, string Body, bool Replayed)> Send(HttpRequestMessage request)
    {
        using (request)
        {
            using var response = await Client.SendAsync(request);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(),
                response.Headers.Contains(ReplayedHeader));
        }
    }

    [Fact]
    public async Task SameKeyAndBody_ReturnsTheFirstResult_AndCreatesOnce()
    {
        var key = NewKey();
        var first = await Send(Submit(key));
        var second = await Send(Submit(key));

        Assert.Equal(HttpStatusCode.Created, first.Status);
        Assert.Equal(HttpStatusCode.Created, second.Status);
        Assert.Equal(first.Body, second.Body);
        Assert.False(first.Replayed);
        Assert.True(second.Replayed);
        Assert.Equal(1, await CountComplaints("Broken pipe"));
    }

    [Fact]
    public async Task SameKeyWithDifferentBody_IsAConflict()
    {
        var key = NewKey();
        await Send(Submit(key));
        var reused = await Send(Submit(key, "Something else"));

        Assert.Equal(HttpStatusCode.Conflict, reused.Status);
        Assert.Contains("idempotency_key_reused", reused.Body);
        Assert.Equal(0, await CountComplaints("Something else"));
    }

    [Fact]
    public async Task KeysBelongToTheirCaller_AndABadKeyIsRejected()
    {
        var other = await CreateMemberAsync("Administrator", _organizationAId);
        var key = NewKey();
        await Send(Submit(key));
        var sameKeyOtherUser = await Send(Submit(key, userId: other.UserId));
        Assert.Equal(HttpStatusCode.Created, sameKeyOtherUser.Status);
        Assert.False(sameKeyOtherUser.Replayed);
        Assert.Equal(2, await CountComplaints("Broken pipe"));

        var bad = await Send(Submit("short"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        Assert.Contains("idempotency_key_invalid", bad.Body);
    }

    [Fact]
    public async Task ExpiredRecord_IsForgotten_AndCleanupDeletesIt()
    {
        var key = NewKey();
        await Send(Submit(key));
        await Db(db => db.IdempotencyRecords.ExecuteUpdateAsync(
            set => set.SetProperty(r => r.ExpiresAt, DateTime.UtcNow.AddMinutes(-1))));

        var later = await Send(Submit(key));
        Assert.Equal(HttpStatusCode.Created, later.Status);
        Assert.False(later.Replayed);
        Assert.Equal(2, await CountComplaints("Broken pipe"));

        await Db(db => db.IdempotencyRecords.ExecuteUpdateAsync(
            set => set.SetProperty(r => r.ExpiresAt, DateTime.UtcNow.AddMinutes(-1))));
        using var scope = Factory.Services.CreateScope();
        var deleted = await scope.ServiceProvider.GetRequiredService<IIdempotencyService>()
            .DeleteExpiredAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, deleted);
    }

    [Fact]
    public async Task RetryAfterAFailureFollowingCommit_ReturnsTheSavedResult()
    {
        var key = NewKey();
        _commitFault.Arm();
        var failed = await Send(Submit(key));
        Assert.True(_commitFault.WasTriggered);
        Assert.Equal(HttpStatusCode.InternalServerError, failed.Status);

        var retry = await Send(Submit(key));
        Assert.Equal(HttpStatusCode.Created, retry.Status);
        Assert.True(retry.Replayed);
        Assert.Equal(1, await CountComplaints("Broken pipe"));
    }

    [Fact]
    public async Task ParallelCopies_CreateOnlyOneComplaint()
    {
        var key = NewKey();
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Send(Submit(key))));

        Assert.All(results, result => Assert.Equal(HttpStatusCode.Created, result.Status));
        Assert.Single(results.Select(result => result.Body).Distinct());
        Assert.Equal(1, await CountComplaints("Broken pipe"));
    }

    [Fact]
    public async Task GuestSubmissionMessageAndUpload_AreSafeToRepeat()
    {
        await Db(db => db.Organizations.Where(o => o.Id == _organizationAId)
            .ExecuteUpdateAsync(set => set.SetProperty(o => o.AllowGuestSubmissions, true)));

        var submitKey = NewKey();
        HttpRequestMessage GuestSubmit()
        {
            var request = new HttpRequestMessage(HttpMethod.Post,
                $"/api/public/organizations/{_organizationASlug}/complaints");
            request.Headers.Add(KeyHeader, submitKey);
            request.Content = JsonContent.Create(new
            {
                acceptedTerms = "platform:1", subject = "Guest problem", description = "Details", submissionMode = "guest",
                guestName = "Guest Person", guestEmail = "guest@example.invalid"
            });
            return request;
        }

        var first = await Send(GuestSubmit());
        using var replay = await Client.SendAsync(GuestSubmit());
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.True(replay.Headers.CacheControl?.NoStore);
        Assert.Equal(first.Body, await replay.Content.ReadAsStringAsync());
        Assert.Equal(1, await CountComplaints("Guest problem"));

        using var submitted = JsonDocument.Parse(first.Body);
        var reference = submitted.RootElement.GetProperty("reference").GetString()!;
        var token = submitted.RootElement.GetProperty("guestAccessToken").GetString()!;
        // The stored copy is encrypted, so the tracking credential is not readable in the database.
        var stored = await Db(db => db.IdempotencyRecords.Select(r => r.ProtectedResponse).SingleAsync());
        Assert.DoesNotContain(token, stored);
        Assert.DoesNotContain(reference, stored);

        HttpRequestMessage Guest(string path, string key, HttpContent content)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"/api/public/complaints/{reference}/{path}");
            request.Headers.Add("X-Guest-Access-Token", token);
            request.Headers.Add(KeyHeader, key);
            request.Content = content;
            return request;
        }

        var messageKey = NewKey();
        var message = await Send(Guest("messages", messageKey, JsonContent.Create(new { body = "Any news?" })));
        var messageAgain = await Send(Guest("messages", messageKey, JsonContent.Create(new { body = "Any news?" })));
        Assert.Equal(HttpStatusCode.Created, message.Status);
        Assert.Equal(message.Body, messageAgain.Body);
        Assert.Equal(1, await Db(db => db.ComplaintMessages.CountAsync(m => m.Body == "Any news?")));

        static MultipartFormDataContent File(string text)
        {
            var content = new MultipartFormDataContent();
            content.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(text)), "file", "notes.txt");
            return content;
        }

        var uploadKey = NewKey();
        var upload = await Send(Guest("attachments", uploadKey, File("first")));
        var uploadAgain = await Send(Guest("attachments", uploadKey, File("first")));
        var different = await Send(Guest("attachments", uploadKey, File("second")));
        Assert.Equal(HttpStatusCode.Created, upload.Status);
        Assert.Equal(upload.Body, uploadAgain.Body);
        Assert.True(uploadAgain.Replayed);
        Assert.Equal(HttpStatusCode.Conflict, different.Status);
        Assert.Equal(1, await Db(db => db.ComplaintAttachments.CountAsync()));
        Assert.Single(Directory.GetFiles(_storageRoot, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task StaffMessage_IsSafeToRepeat()
    {
        var key = NewKey();
        HttpRequestMessage Message()
        {
            var request = AuthorizedRequest(HttpMethod.Post, $"{ComplaintsPath}/{_complaintAId}/messages");
            request.Headers.Add(KeyHeader, key);
            request.Content = JsonContent.Create(new { body = "We are on it.", messageType = "PublicReply" });
            return request;
        }

        var first = await Send(Message());
        var second = await Send(Message());

        Assert.Equal(HttpStatusCode.Created, first.Status);
        Assert.Equal(first.Body, second.Body);
        Assert.True(second.Replayed);
        Assert.Equal(1, await Db(db => db.ComplaintMessages.CountAsync()));
    }
}

[Collection(SqlServerCollection.Name)]
public sealed class AccountAndSlaAuditTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    private const string Password = "Correct-horse-battery-1!";

    private async Task<List<AccountAuditEvent>> Events()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        return await db.AccountAuditEvents.AsNoTracking().OrderBy(a => a.Id).ToListAsync();
    }

    private async Task<int> CreateAccount(string email)
    {
        using var scope = Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
        var user = new User
        {
            UserName = email, Email = email, FullName = "Audit Test User", EmailConfirmed = true, IsActive = true
        };
        var created = await users.CreateAsync(user, Password);
        Assert.True(created.Succeeded);
        return user.Id;
    }

    private async Task<HttpStatusCode> SignIn(string email, string password)
    {
        using var response = await Client.PostAsJsonAsync("/api/auth/login", new { email, password });
        return response.StatusCode;
    }

    [Fact]
    public async Task SignInsLockoutAndSignOut_AreAudited_WithoutSecrets()
    {
        const string email = "audited@example.invalid";
        var userId = await CreateAccount(email);

        Assert.Equal(HttpStatusCode.OK, await SignIn(email, Password));
        await SignIn("unknown@example.invalid", Password);
        for (var attempt = 0; attempt < 6; attempt++) await SignIn(email, "Wrong-password-1!");

        using var signOut = AuthorizedRequestAs(userId, HttpMethod.Post, "/api/me/sessions/revoke");
        using var signedOut = await Client.SendAsync(signOut);
        Assert.True(signedOut.IsSuccessStatusCode);

        var events = await Events();
        Assert.Single(events, e => e.EventType == AccountAuditEventTypes.SignInSucceeded && e.UserId == userId);
        Assert.Single(events, e => e.EventType == AccountAuditEventTypes.SignInFailed && e.UserId == null);
        Assert.Equal(6, events.Count(e => e.EventType == AccountAuditEventTypes.SignInFailed && e.UserId == userId));
        Assert.Single(events, e => e.EventType == AccountAuditEventTypes.AccountLockedOut && e.UserId == userId);
        Assert.Single(events, e => e.EventType == AccountAuditEventTypes.SignedOut && e.UserId == userId);
        Assert.All(events, e => Assert.False(string.IsNullOrEmpty(e.CorrelationId)));

        var log = ReadLog();
        Assert.Contains("was locked after repeated failed sign-ins", log);
        Assert.DoesNotContain(Password, log);
        Assert.DoesNotContain("Wrong-password-1!", log);
        Assert.DoesNotContain(email, log);
    }

    [Fact]
    public async Task SlaPolicyChanges_AreAudited_AndRepeatsAreNot()
    {
        async Task Put(int response, int resolution, bool active)
        {
            using var request = AuthorizedRequest(HttpMethod.Put,
                $"/api/organizations/{_organizationAId}/sla-policy");
            request.Content = JsonContent.Create(new
            {
                responseTargetMinutes = response, resolutionTargetMinutes = resolution, isActive = active
            });
            using var result = await Client.SendAsync(request);
            Assert.True(result.IsSuccessStatusCode);
        }

        await Put(60, 600, true);
        await Put(60, 600, true);
        await Put(30, 600, true);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var events = await db.OrganizationAuditEvents.AsNoTracking()
            .Where(a => a.EventType.StartsWith("SlaPolicy")).OrderBy(a => a.Id).ToListAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["SlaPolicyCreated", "SlaPolicyUpdated"], events.Select(e => e.EventType));
        Assert.All(events, e => Assert.Equal(_userId, e.ActorUserId));
    }
}

using ComplaintManagement.Api.HostedServices;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using ComplaintManagement.Infrastructure.Data;
using System.Data.Common;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Testcontainers.MsSql;
using Xunit;

namespace ComplaintManagement.Tests;

// Test-only fault injection. Never registered in the production API.
public sealed class FaultInjectingClaimsTransformation
    : IClaimsTransformation
{
    public const string SecretMarker =
        "BE-PRODUCTION-TEST-INTERNAL-EXCEPTION-MARKER";

    public volatile bool ThrowOnTransform;

    public Task<ClaimsPrincipal> TransformAsync(
        ClaimsPrincipal principal)
    {
        if (ThrowOnTransform)
            throw new InvalidOperationException(SecretMarker);

        return Task.FromResult(principal);
    }
}

// Base for every integration test class. Each test gets its own database and its own application host;
// the SQL Server (or Docker container) itself is shared through the "SqlServer" collection fixture.
public abstract class IntegrationTestBase : IAsyncLifetime
{
    protected const string Issuer = "ComplaintManagement.Tests";

    protected const string Audience = "ComplaintManagement.Tests.Client";

    protected const string SigningKey = "dGVzdC1vbmx5LXNpZ25pbmcta2V5LWF0LWxlYXN0LTMyLWJ5dGVzIQ==";

    protected readonly SqlServerFixture _sqlServer;

    protected string _databaseName = string.Empty;

    protected WebApplicationFactory<Program>? _factory;

    protected HttpClient? _client;

    protected int _userId;

    protected int _organizationAId;

    protected int _organizationBId;

    protected string _organizationASlug = string.Empty;

    protected string _organizationBSlug = string.Empty;

    protected int _complaintAId;

    protected int _complaintBId;

    protected readonly CapturingEmailService _emailService = new();

    protected readonly FaultInjectingClaimsTransformation
        _claimsTransformation = new();

    protected string _storageRoot = string.Empty;

    protected string _logRoot = string.Empty;

    protected readonly FailAfterCommitInterceptor _commitFault = new();
    /// <summary>The application's clock. Real time until a test freezes it.</summary>
    protected readonly TestClock _clock = new();

    protected IntegrationTestBase(SqlServerFixture sqlServer) => _sqlServer = sqlServer;

    public async ValueTask InitializeAsync()
    {
        _databaseName = _sqlServer.NewDatabaseName("Tests");
        var databaseName = _databaseName;
        var connectionString = _sqlServer.ConnectionStringFor(databaseName);

        _storageRoot = Path.Combine(Path.GetTempPath(), "ccms-attachment-tests", Guid.NewGuid().ToString("N"));
        _logRoot = Path.Combine(Path.GetTempPath(), "ccms-log-tests", Guid.NewGuid().ToString("N"));
        var settings = new Dictionary<string, string?>
        {
            ["LogFiles:Path"] = Path.Combine(_logRoot, "test-.log"),
            ["ConnectionStrings:ComplaintDatabase"] = connectionString,
            ["AttachmentStorage:RootPath"] = _storageRoot,
            // Cleanup jobs stay off so a startup run cannot race tests that call them directly.
            ["AttachmentStorage:PurgeIntervalHours"] = "0",
            ["AnonymousRetention:IntervalMinutes"] = "0",
            ["Idempotency:CleanupIntervalMinutes"] = "0",
            ["Sessions:CleanupIntervalMinutes"] = "0",
            ["AccountDeletion:IntervalHours"] = "0",
            ["AccountAudit:CleanupIntervalHours"] = "0",
            // Tests create platform administrators themselves, whatever the developer's own settings say.
            ["PlatformAdmin:Email"] = "",
            ["PlatformAdmin:Password"] = "",
            // Live connections are rechecked often so the expiry tests do not have to wait.
            ["LiveUpdates:SessionCheckSeconds"] = "1",
            ["Jwt:SigningKey"] = SigningKey,
            ["Jwt:Issuer"] = Issuer,
            ["Jwt:Audience"] = Audience,
            ["Email:SmtpHost"] = "localhost",
            ["Email:SmtpPort"] = "1025",
            ["Email:SmtpUsername"] = "test",
            ["Email:SmtpPassword"] = "test",
            ["Email:SenderEmail"] = "test@example.invalid",
            ["Email:VerificationBaseUrl"] = "https://example.invalid",
            ["Cors:AllowedOrigins:0"] = "https://frontend.example.invalid"
        };

        // Create the isolated catalog before EF probes it so SQL client connection
        // recovery does not delay each test when the database does not exist yet.
        var master = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" };
        await using (var sql = new Microsoft.Data.SqlClient.SqlConnection(master.ConnectionString))
        {
            await sql.OpenAsync();
            await using var create = sql.CreateCommand();
            create.CommandTimeout = 120;
            create.CommandText = $"CREATE DATABASE [{databaseName}]";
            await create.ExecuteNonQueryAsync();
        }

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(settings));

            // Replace the application's DbContext registration explicitly. This prevents
            // the test host from accidentally retaining the developer's appsettings DB.
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ComplaintDbContext>();
                services.RemoveAll<DbContextOptions<ComplaintDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<ComplaintDbContext>>();
                services.AddDbContext<ComplaintDbContext>(options =>
                    options.UseSqlServer(connectionString).AddInterceptors(_commitFault));
                services.RemoveAll<IEmailService>();
                services.AddSingleton<IEmailService>(_emailService);
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(_clock);
                services.RemoveAll<IClaimsTransformation>();
                services.AddSingleton<IClaimsTransformation>(
                    _claimsTransformation);

                // Keep the test JWT issuer, audience and signing key exactly aligned with
                // the tokens generated by this fixture.
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.MapInboundClaims = false;
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = new SymmetricSecurityKey(Convert.FromBase64String(SigningKey)),
                        ValidateIssuer = true,
                        ValidIssuer = Issuer,
                        ValidateAudience = true,
                        ValidAudience = Audience,
                        ValidateLifetime = true,
                        RequireExpirationTime = true,
                        ClockSkew = TimeSpan.FromSeconds(30)
                    };
                });
            });
        });
        // No cookie handling. Account emails are queued, so the client waits for them before a test looks.
        _client = _factory.CreateDefaultClient(new RedirectHandler(), new WaitForAccountEmails(_factory.Services));

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        await db.Database.EnsureCreatedAsync();

        var uniqueSuffix = Guid.NewGuid().ToString("N");
        var testEmail = $"tenant-test-{uniqueSuffix}@example.invalid";
        var user = new User
        {
            UserName = testEmail,
            NormalizedUserName = testEmail.ToUpperInvariant(),
            Email = testEmail,
            NormalizedEmail = testEmail.ToUpperInvariant(),
            EmailConfirmed = true,
            PasswordHash = "not-used-in-this-test",
            SecurityStamp = Guid.NewGuid().ToString("N"),
            FullName = "Tenant Test User",
            IsActive = true
        };
        var organizationA = new Organization { Name = "Tenant A", Slug = $"tenant-a-{uniqueSuffix}", IsActive = true };
        var organizationB = new Organization { Name = "Tenant B", Slug = $"tenant-b-{uniqueSuffix}", IsActive = true };

        db.Users.Add(user);
        db.Organizations.AddRange(organizationA, organizationB);
        await db.SaveChangesAsync();

        _userId = user.Id;
        _organizationAId = organizationA.Id;
        _organizationBId = organizationB.Id;
        _organizationASlug = organizationA.Slug;
        _organizationBSlug = organizationB.Slug;

        var complaintA = new Complaint
        {
            OrganizationId = _organizationAId,
            Subject = "Tenant A complaint",
            Description = "Belongs to tenant A",
            Status = "Submitted",
            SubmittedAt = DateTime.UtcNow
        };
        var complaintB = new Complaint
        {
            OrganizationId = _organizationBId,
            Subject = "Tenant B complaint",
            Description = "Belongs to tenant B",
            Status = "Submitted",
            SubmittedAt = DateTime.UtcNow
        };

        db.OrganizationMemberships.Add(new OrganizationMembership
        {
            OrganizationId = _organizationAId,
            UserId = _userId,
            Role = "Owner",
            IsActive = true
        });
        db.Complaints.AddRange(complaintA, complaintB);
        await db.SaveChangesAsync();

        _complaintAId = complaintA.Id;
        _complaintBId = complaintB.Id;
    }

    protected async Task<JsonDocument> SendAdministrationRequest(
        HttpStatusCode expected, HttpRequestMessage request, object? body = null)
    {
        using (request)
        {
            if (body is not null) request.Content = JsonContent.Create(body);
            using var response = await Client.SendAsync(request);
            Assert.True(response.StatusCode == expected,
                $"{request.Method} {request.RequestUri}: expected {expected}, received {response.StatusCode}");
            var text = await response.Content.ReadAsStringAsync();
            return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
        }
    }

    protected async Task<int> GetOwnMembershipIdAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        return await db.OrganizationMemberships.Where(m =>
            m.OrganizationId == _organizationAId && m.UserId == _userId).Select(m => m.Id).SingleAsync();
    }

    protected async Task<string> GetComplaintReferenceAsync(int? submitterId = null)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var complaint = await db.Complaints.SingleAsync(c => c.Id == _complaintAId);
        complaint.PublicReference ??= "CMP-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        if (submitterId.HasValue)
            complaint.SubmittedByUserId = submitterId;
        await db.SaveChangesAsync();
        return complaint.PublicReference;
    }

    protected async Task<(int UserId, int MembershipId)> CreateMemberAsync(string role, int organizationId)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var email = $"member-{Guid.NewGuid():N}@example.invalid";
        var user = new User
        {
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true,
            PasswordHash = "not-used-in-this-test",
            SecurityStamp = Guid.NewGuid().ToString("N"),
            FullName = "Membership Test User",
            IsActive = true
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var membership = new OrganizationMembership
        {
            OrganizationId = organizationId, UserId = user.Id,
            Role = role, IsActive = true, JoinedAt = DateTime.UtcNow
        };
        db.OrganizationMemberships.Add(membership);
        await db.SaveChangesAsync();
        return (user.Id, membership.Id);
    }

    protected async Task<string> CreateInvitationAsync(string email)
    {
        using var request = AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationAId}/invitations");
        request.Content = JsonContent.Create(new { email, role = "ComplaintHandler" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return ExtractInvitationToken(_emailService.LastHtmlBody);
    }

    protected async Task<int> CreateConfirmedUserAsync(string email)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var user = new User
        {
            UserName = email,
            NormalizedUserName = email.ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            EmailConfirmed = true,
            PasswordHash = "not-used-in-this-test",
            SecurityStamp = Guid.NewGuid().ToString("N"),
            FullName = "Invitation Test User",
            IsActive = true
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }

    protected const string AccountPassword = "Original1!";

    protected sealed record BrowserSession(string Access, string Refresh, string SetCookie, string Body);

    protected async Task<BrowserSession> SignInAsync(string email, string password = AccountPassword)
    {
        using var response = await Client.PostAsJsonAsync("/api/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadSessionAsync(response);
    }

    protected async Task<HttpResponseMessage> RefreshAsync(
        string refreshToken, string? header = "1", string? fetchSite = null, string? origin = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("Cookie", $"ccms_refresh={refreshToken}");
        if (header is not null) request.Headers.Add("X-CCMS-Session", header);
        if (fetchSite is not null) request.Headers.Add("Sec-Fetch-Site", fetchSite);
        if (origin is not null) request.Headers.Add("Origin", origin);
        return await Client.SendAsync(request);
    }

    protected async Task<BrowserSession> RefreshedAsync(string refreshToken)
    {
        using var response = await RefreshAsync(refreshToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadSessionAsync(response);
    }

    private static async Task<BrowserSession> ReadSessionAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), v => v.StartsWith("ccms_refresh="));
        var refresh = cookie["ccms_refresh=".Length..cookie.IndexOf(';')];
        using var document = JsonDocument.Parse(body);
        return new BrowserSession(document.RootElement.GetProperty("accessToken").GetString()!, refresh, cookie, body);
    }

    /// <summary>A verified account that can really sign in.</summary>
    protected async Task<(int Id, string Email)> CreateAccountAsync(string password = AccountPassword)
    {
        using var scope = Factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<User>>();
        var email = $"account-{Guid.NewGuid():N}@example.invalid";
        var user = new User
        {
            UserName = email, Email = email, FullName = "Account Test User", EmailConfirmed = true, IsActive = true
        };
        var created = await users.CreateAsync(user, password);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        await AcceptPlatformTermsAsync(user.Id);
        return (user.Id, email);
    }

    /// <summary>Real sign-ins are asked for the terms; accounts that sign in during a test have already agreed.</summary>
    protected Task AcceptPlatformTermsAsync(int userId) => WithDbAsync(async db =>
    {
        db.TermsAcceptances.Add(new TermsAcceptance { UserId = userId, Version = 1, AcceptedAt = DateTime.UtcNow });
        return await db.SaveChangesAsync();
    });

    protected async Task<T> WithDbAsync<T>(Func<ComplaintDbContext, Task<T>> work)
    {
        using var scope = Factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<ComplaintDbContext>());
    }

    protected static string ExtractCode(string html)
    {
        var match = Regex.Match(html, "<strong>([0-9]{6})</strong>");
        Assert.True(match.Success, "The email did not contain a six-digit code.");
        return match.Groups[1].Value;
    }

    protected static string WrongCode(string code) => code == "000000" ? "000001" : "000000";

    /// <summary>What a caller can compare between two responses: everything but the per-request references.</summary>
    protected static async Task<string> ComparableAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        var body = System.Text.Json.Nodes.JsonNode.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text)!.AsObject();
        foreach (var name in new[] { "errorReference", "traceId", "correlationId" }) body.Remove(name);
        return $"{(int)response.StatusCode} {body.ToJsonString()}";
    }

    /// <summary>Time that stands still on request, so that expiry edges can be tested to the second.</summary>
    protected sealed class TestClock : TimeProvider
    {
        private DateTimeOffset? _now;

        public override DateTimeOffset GetUtcNow() => _now ?? System.GetUtcNow();

        public void Freeze(DateTimeOffset? at = null) => _now = (at ?? System.GetUtcNow()).ToUniversalTime();

        public void Advance(TimeSpan by) => _now = GetUtcNow() + by;
    }

    protected static string ExtractInvitationToken(string html)
    {
        var match = Regex.Match(html, "#token=([A-Za-z0-9_-]+)");
        Assert.True(match.Success, "Invitation email did not contain the expected token fragment.");
        return match.Groups[1].Value;
    }

    protected HttpRequestMessage AuthorizedRequest(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        return AuthorizedRequestAs(_userId, method, path);
    }

    protected HttpRequestMessage AuthorizedRequestAs(int userId, HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", CreateToken(userId));
        return request;
    }

    protected string CreateToken(int userId)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var stamp = db.Users.Where(u => u.Id == userId).Select(u => u.SecurityStamp).Single();
        var version = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(stamp!)));
        var key = new SymmetricSecurityKey(Convert.FromBase64String(SigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var now = DateTime.UtcNow;
        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: [new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()), new Claim("session_version", version)],
            notBefore: now.AddSeconds(-5),
            expires: now.AddMinutes(5),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    protected sealed class FailAfterCommitInterceptor : DbTransactionInterceptor
    {
        private int _armed;
        private int _triggered;

        public bool WasTriggered => Volatile.Read(ref _triggered) == 1;

        public void Arm()
        {
            Interlocked.Exchange(ref _triggered, 0);
            Interlocked.Exchange(ref _armed, 1);
        }

        public void Disarm() => Interlocked.Exchange(ref _armed, 0);

        public override Task TransactionCommittedAsync(
            DbTransaction transaction,
            TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _armed, 0) == 1)
            {
                Interlocked.Exchange(ref _triggered, 1);
                throw new InvalidOperationException(
                    "Simulated failure after SQL Server committed.");
            }

            return Task.CompletedTask;
        }
    }

    private sealed class WaitForAccountEmails(IServiceProvider services) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = await base.SendAsync(request, ct);
            var queue = services.GetRequiredService<AccountEmailQueue>();
            while (queue.Pending > 0) await Task.Delay(10, ct);
            return response;
        }
    }

    protected sealed class CapturingEmailService : IEmailService
    {
        /// <summary>While set and unfinished, a send waits on it, like a slow mail server.</summary>
        public TaskCompletionSource? Gate { get; set; }

        public string LastRecipient { get; private set; } = string.Empty;
        public string LastHtmlBody { get; private set; } = string.Empty;
        public int SuccessfulSendCount { get; private set; }
        public int FailNextSends { get; set; }

        /// <summary>Every message "sent", in order. No real e-mail leaves a test.</summary>
        public List<(string Recipient, string Subject, string HtmlBody)> Sent { get; } = [];

        public async Task SendEmailAsync(
            string recipient,
            string subject,
            string htmlBody,
            CancellationToken cancellationToken = default)
        {
            if (FailNextSends > 0)
            {
                FailNextSends--;
                throw new InvalidOperationException(
                    "Simulated SMTP failure");
            }

            LastRecipient = recipient;
            LastHtmlBody = htmlBody;
            SuccessfulSendCount++;
            Sent.Add((recipient, subject, htmlBody));
            if (Gate is { } gate) await gate.Task.WaitAsync(cancellationToken);
        }
    }

    /// <summary>The text of this test host's log files.</summary>
    protected string ReadLog()
    {
        if (!Directory.Exists(_logRoot)) return string.Empty;
        var text = new StringBuilder();
        foreach (var file in Directory.GetFiles(_logRoot).Order())
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            text.Append(reader.ReadToEnd());
        }

        return text.ToString();
    }

    protected HttpClient Client => _client ?? throw new InvalidOperationException("Test client not initialized.");

    protected WebApplicationFactory<Program> Factory => _factory ?? throw new InvalidOperationException("Factory not initialized.");

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_factory is not null) await _factory.DisposeAsync();
        await DeleteFolderAsync(_storageRoot);
        // The logger may still be closing its file when the host stops, so deleting waits and retries.
        await DeleteFolderAsync(_logRoot);
        if (_databaseName.Length > 0) await _sqlServer.DropAsync(_databaseName);
    }

    private static async Task DeleteFolderAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        for (var attempt = 1; attempt <= 10; attempt++)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                return;
            }
            catch (IOException) when (attempt < 10)
            {
                await Task.Delay(100 * attempt);
            }
            catch (IOException)
            {
                return; // A temporary test folder that cannot be removed must not fail the test.
            }
        }
    }
}

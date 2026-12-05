using System.Data.Common;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ComplaintManagement.Api.Attachments;
using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Models;
using ComplaintManagement.Api.Services;
using ComplaintManagement.Api.Services.Email;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Mvc.Testing;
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

// Tests run against a throwaway SQL Server in Docker by default. Setting the
// CCMS_TEST_SQLSERVER environment variable to a server connection string (for example
// Server=.\SQLEXPRESS;Integrated Security=true;TrustServerCertificate=true, or just .\SQLEXPRESS) runs them on
// that server instead. Each test then gets its own database named Complaint(Tests|Migrations)_<32 hex>,
// and only databases with that exact shape that this run created are ever dropped.
public sealed class SqlServerFixture : IAsyncLifetime
{
    public const string ExternalServerVariable = "CCMS_TEST_SQLSERVER";

    private static readonly Regex OwnedName =
        new("^Complaint(Tests|Migrations)_[0-9a-f]{32}$", RegexOptions.CultureInvariant);

    private readonly string? _external =
        Environment.GetEnvironmentVariable(ExternalServerVariable) is { } value && !string.IsNullOrWhiteSpace(value)
            ? NormalizeServerSetting(value)
            : null;
    private MsSqlContainer? _container;
    private readonly System.Collections.Concurrent.ConcurrentBag<string> _created = new();

    public bool UsesExternalServer => _external is not null;

    // Accepts a full connection string, or just a server name such as .\SQLEXPRESS, which then
    // uses Windows sign-in. Anything that is not a usable setting fails with a plain explanation
    // instead of a failure inside every test.
    public static string NormalizeServerSetting(string setting)
    {
        var trimmed = setting.Trim();
        var connectionString = trimmed.Contains('=')
            ? trimmed
            : $"Server={trimmed};Integrated Security=true;TrustServerCertificate=true";
        try
        {
            var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString);
            if (string.IsNullOrWhiteSpace(builder.DataSource) || builder.DataSource.StartsWith('<'))
                throw new ArgumentException("No server name.");
            return builder.ConnectionString;
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException(
                $"{ExternalServerVariable} must be a SQL Server name such as .\\SQLEXPRESS or a full connection string such as " +
                "Server=.\\SQLEXPRESS;Integrated Security=true;TrustServerCertificate=true. " +
                $"To use Docker instead, remove the variable (PowerShell: Remove-Item Env:{ExternalServerVariable}).");
        }
    }

    public string GetConnectionString() => _external ?? _container!.GetConnectionString();

    // Only names this fixture generates may be dropped; the real application database never matches.
    public static bool IsOwnedDatabaseName(string name) => OwnedName.IsMatch(name);

    public string NewDatabaseName(string kind)
    {
        var name = $"Complaint{kind}_{Guid.NewGuid():N}";
        if (!IsOwnedDatabaseName(name))
            throw new ArgumentException($"Unsupported test database kind '{kind}'.", nameof(kind));
        _created.Add(name);
        return name;
    }

    public string ConnectionStringFor(string databaseName) =>
        new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(GetConnectionString())
        {
            InitialCatalog = databaseName
        }.ConnectionString;

    public async Task DropAsync(string databaseName)
    {
        // The Docker container is discarded as a whole, so only an external server needs cleaning.
        if (!UsesExternalServer || !IsOwnedDatabaseName(databaseName)) return;

        Microsoft.Data.SqlClient.SqlConnection.ClearAllPools();
        var master = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(GetConnectionString())
        {
            InitialCatalog = "master"
        };
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(master.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 120;
        command.CommandText =
            $"IF DB_ID(N'{databaseName}') IS NOT NULL BEGIN " +
            $"ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{databaseName}]; END";
        await command.ExecuteNonQueryAsync();
    }

    public Task InitializeAsync()
    {
        if (_external is not null) return Task.CompletedTask;

        _container = new MsSqlBuilder("ccms-sqlserver-test:2022-stable")
            .WithPassword("Test_only_Password!2026")
            .Build();
        return _container.StartAsync();
    }

    public async Task DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
            return;
        }

        // Anything a test did not already drop (for example after a failed test).
        foreach (var name in _created)
        {
            try { await DropAsync(name); } catch { /* leave it; the next run uses new names */ }
        }
    }
}


// Test-only fault injection. Never registered in the production API.
internal sealed class FaultInjectingClaimsTransformation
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

public sealed class TenantIsolationTests : IClassFixture<SqlServerFixture>, IAsyncLifetime
{
    private const string Issuer = "ComplaintManagement.Tests";
    private const string Audience = "ComplaintManagement.Tests.Client";
    private const string SigningKey = "dGVzdC1vbmx5LXNpZ25pbmcta2V5LWF0LWxlYXN0LTMyLWJ5dGVzIQ==";

    private readonly SqlServerFixture _sqlServer;
    private string _databaseName = string.Empty;
    private WebApplicationFactory<Program>? _factory;
    private HttpClient? _client;
    private int _userId;
    private int _organizationAId;
    private int _organizationBId;
    private string _organizationASlug = string.Empty;
    private string _organizationBSlug = string.Empty;
    private int _complaintAId;
    private int _complaintBId;
    private readonly CapturingEmailService _emailService = new();
    private readonly FaultInjectingClaimsTransformation
        _claimsTransformation = new();
    private string _storageRoot = string.Empty;
    private readonly FailAfterCommitInterceptor _commitFault = new();

    public TenantIsolationTests(SqlServerFixture sqlServer) => _sqlServer = sqlServer;

    public async Task InitializeAsync()
    {
        _databaseName = _sqlServer.NewDatabaseName("Tests");
        var databaseName = _databaseName;
        var connectionString = _sqlServer.ConnectionStringFor(databaseName);

        _storageRoot = Path.Combine(Path.GetTempPath(), "ccms-attachment-tests", Guid.NewGuid().ToString("N"));
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:ComplaintDatabase"] = connectionString,
            ["AttachmentStorage:RootPath"] = _storageRoot,
            // Cleanup jobs stay off so a startup run cannot race tests that call them directly.
            ["AttachmentStorage:PurgeIntervalHours"] = "0",
            ["AnonymousRetention:IntervalMinutes"] = "0",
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
        _client = _factory.CreateClient();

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




    [Fact]
    public async Task VerificationResend_RecoversFailedRegistrationWithoutRevealingAccountStatus()
    {
        const string email = "verification-recipient@example.invalid";
        const string password = "FreshAccess!2026";
        const string resendPath = "/api/auth/resend-verification";
        _emailService.FailNextSends = 1;
        using var registration = await Client.PostAsJsonAsync("/api/auth/register",
            new { fullName = "Test Recipient", email, password, confirmPassword = password });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, registration.StatusCode);
        var registrationError = await registration.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("verification_email_unavailable", registrationError.GetProperty("code").GetString());

        using var unverifiedLogin = await Client.PostAsJsonAsync("/api/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.Forbidden, unverifiedLogin.StatusCode);
        using var unknown = await Client.PostAsJsonAsync(resendPath, new { email = "missing-recipient@example.invalid" });
        Assert.Equal(HttpStatusCode.OK, unknown.StatusCode);
        Assert.Equal(0, _emailService.SuccessfulSendCount);

        using var resend = await Client.PostAsJsonAsync(resendPath, new { email });
        Assert.Equal(HttpStatusCode.OK, resend.StatusCode);
        var genericResponse = await unknown.Content.ReadAsStringAsync();
        Assert.Equal(genericResponse, await resend.Content.ReadAsStringAsync());
        Assert.Equal(1, _emailService.SuccessfulSendCount);
        Assert.Equal(email, _emailService.LastRecipient);

        var html = WebUtility.HtmlDecode(_emailService.LastHtmlBody);
        var verificationLink = Regex.Match(html, "href=\"([^\"]+)\"").Groups[1].Value;
        var uri = new Uri(verificationLink);
        Assert.Equal("https", uri.Scheme);
        Assert.Equal("example.invalid", uri.Host);
        Assert.Equal("/verify-email", uri.AbsolutePath);
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(uri.Query);
        using var confirmed = await Client.PostAsJsonAsync("/api/auth/confirm-email",
            new { userId = query["userId"].ToString(), token = query["token"].ToString() });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);

        // Accounts imported before session versioning may have no security stamp.
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var imported = await db.Users.SingleAsync(u => u.Email == email);
            imported.SecurityStamp = null;
            await db.SaveChangesAsync();
        }

        using var verifiedLogin = await Client.PostAsJsonAsync("/api/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, verifiedLogin.StatusCode);
        var credentials = await verifiedLogin.Content.ReadFromJsonAsync<JsonElement>();
        using var context = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        context.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", credentials.GetProperty("accessToken").GetString());
        using var contextResponse = await Client.SendAsync(context);
        Assert.Equal(HttpStatusCode.OK, contextResponse.StatusCode);
        var account = await contextResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(account.GetProperty("memberships").EnumerateArray());

        using var alreadyVerified = await Client.PostAsJsonAsync(resendPath, new { email });
        Assert.Equal(genericResponse, await alreadyVerified.Content.ReadAsStringAsync());
        Assert.Equal(1, _emailService.SuccessfulSendCount);
    }

    [Fact]
    public async Task PasswordRecovery_ForgotPassword_DoesNotRevealAccountExistence()
    {
        var email = $"recovery-{Guid.NewGuid():N}@example.invalid";
        var unknownEmail = $"unknown-{Guid.NewGuid():N}@example.invalid";

        using (var scope = Factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<
                Microsoft.AspNetCore.Identity.UserManager<User>>();

            var user = new User
            {
                UserName = email,
                Email = email,
                FullName = "Recovery Test User",
                EmailConfirmed = true,
                IsActive = true
            };

            var created = await userManager.CreateAsync(
                user, "OriginalPass!2026");

            Assert.True(
                created.Succeeded,
                string.Join("; ", created.Errors.Select(e => e.Description)));
        }

        using var unknownResponse = await Client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new { email = unknownEmail });

        Assert.Equal(HttpStatusCode.OK, unknownResponse.StatusCode);
        Assert.Equal(0, _emailService.SuccessfulSendCount);

        var unknownBody = await unknownResponse.Content.ReadAsStringAsync();

        using var existingResponse = await Client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new { email });

        Assert.Equal(HttpStatusCode.OK, existingResponse.StatusCode);

        var existingBody = await existingResponse.Content.ReadAsStringAsync();

        Assert.Equal(unknownBody, existingBody);
        Assert.Equal(1, _emailService.SuccessfulSendCount);
        Assert.Equal(email, _emailService.LastRecipient);
        Assert.Contains("/reset-password", _emailService.LastHtmlBody);
    }

    [Fact]
    public async Task PasswordRecovery_ResetToken_ChangesPassword_And_CannotBeReused()
    {
        var email = $"reset-{Guid.NewGuid():N}@example.invalid";
        const string originalPassword = "OriginalPass!2026";
        const string newPassword = "UpdatedPass!2026";

        using (var scope = Factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<
                Microsoft.AspNetCore.Identity.UserManager<User>>();

            var user = new User
            {
                UserName = email,
                Email = email,
                FullName = "Password Reset Test User",
                EmailConfirmed = true,
                IsActive = true
            };

            var created = await userManager.CreateAsync(user, originalPassword);

            Assert.True(
                created.Succeeded,
                string.Join("; ", created.Errors.Select(e => e.Description)));
        }

        using (var originalLogin = await Client.PostAsJsonAsync(
            "/api/auth/login",
            new { email, password = originalPassword }))
        {
            Assert.Equal(HttpStatusCode.OK, originalLogin.StatusCode);
        }

        using (var forgotResponse = await Client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new { email }))
        {
            Assert.Equal(HttpStatusCode.OK, forgotResponse.StatusCode);
        }

        Assert.Equal(email, _emailService.LastRecipient);

        var html = WebUtility.HtmlDecode(_emailService.LastHtmlBody);
        var linkMatch = Regex.Match(html, "href=\"([^\"]+/reset-password[^\"]+)\"");

        Assert.True(linkMatch.Success, "Password reset email has no reset link.");

        var resetUrl = new Uri(linkMatch.Groups[1].Value);
        var parameters = Microsoft.AspNetCore.WebUtilities.QueryHelpers
            .ParseQuery(resetUrl.Query);

        var userId = parameters["userId"].ToString();
        var token = parameters["token"].ToString();

        Assert.False(string.IsNullOrWhiteSpace(userId));
        Assert.False(string.IsNullOrWhiteSpace(token));

        using (var invalidReset = await Client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new
            {
                userId,
                token = "invalid-reset-token",
                newPassword,
                confirmPassword = newPassword
            }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, invalidReset.StatusCode);
        }

        using (var successfulReset = await Client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new
            {
                userId,
                token,
                newPassword,
                confirmPassword = newPassword
            }))
        {
            Assert.Equal(HttpStatusCode.OK, successfulReset.StatusCode);
        }

        using (var oldLogin = await Client.PostAsJsonAsync(
            "/api/auth/login",
            new { email, password = originalPassword }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);
        }

        using (var newLogin = await Client.PostAsJsonAsync(
            "/api/auth/login",
            new { email, password = newPassword }))
        {
            Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);
        }

        using (var reusedReset = await Client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new
            {
                userId,
                token,
                newPassword = "AnotherPass!2026",
                confirmPassword = "AnotherPass!2026"
            }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, reusedReset.StatusCode);
        }
    }

    [Fact]
    public async Task PasswordRecovery_ResetPassword_RejectsWeakPassword()
    {
        var email = $"weak-reset-{Guid.NewGuid():N}@example.invalid";

        using (var scope = Factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<
                Microsoft.AspNetCore.Identity.UserManager<User>>();

            var user = new User
            {
                UserName = email,
                Email = email,
                FullName = "Weak Password Test User",
                EmailConfirmed = true,
                IsActive = true
            };

            var created = await userManager.CreateAsync(
                user, "OriginalPass!2026");

            Assert.True(
                created.Succeeded,
                string.Join("; ", created.Errors.Select(e => e.Description)));
        }

        using (var forgotResponse = await Client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new { email }))
        {
            Assert.Equal(HttpStatusCode.OK, forgotResponse.StatusCode);
        }

        var html = WebUtility.HtmlDecode(_emailService.LastHtmlBody);
        var linkMatch = Regex.Match(html, "href=\"([^\"]+/reset-password[^\"]+)\"");

        Assert.True(linkMatch.Success, "Password reset link not found.");

        var url = new Uri(linkMatch.Groups[1].Value);
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(url.Query);

        var userId = query["userId"].ToString();
        var token = query["token"].ToString();

        using var resetResponse = await Client.PostAsJsonAsync(
            "/api/auth/reset-password",
            new
            {
                userId,
                token,
                newPassword = "weakpassword123",
                confirmPassword = "weakpassword123"
            });

        Assert.Equal(HttpStatusCode.BadRequest, resetResponse.StatusCode);

        using var originalLogin = await Client.PostAsJsonAsync(
            "/api/auth/login",
            new { email, password = "OriginalPass!2026" });

        Assert.Equal(HttpStatusCode.OK, originalLogin.StatusCode);
    }

    [Fact]
    public async Task PasswordRecovery_EmailFailure_DoesNotExposeAccount()
    {
        var email = $"smtp-failure-{Guid.NewGuid():N}@example.invalid";
        var unknownEmail = $"unknown-{Guid.NewGuid():N}@example.invalid";

        using (var scope = Factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<
                Microsoft.AspNetCore.Identity.UserManager<User>>();

            var user = new User
            {
                UserName = email,
                Email = email,
                FullName = "SMTP Failure Test User",
                EmailConfirmed = true,
                IsActive = true
            };

            var created = await userManager.CreateAsync(
                user, "OriginalPass!2026");

            Assert.True(
                created.Succeeded,
                string.Join("; ", created.Errors.Select(e => e.Description)));
        }

        using var unknownResponse = await Client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new { email = unknownEmail });

        Assert.Equal(HttpStatusCode.OK, unknownResponse.StatusCode);

        var unknownBody = await unknownResponse.Content.ReadAsStringAsync();

        _emailService.FailNextSends = 1;

        using var failedDeliveryResponse = await Client.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new { email });

        Assert.Equal(HttpStatusCode.OK, failedDeliveryResponse.StatusCode);

        var failedDeliveryBody =
            await failedDeliveryResponse.Content.ReadAsStringAsync();

        Assert.Equal(unknownBody, failedDeliveryBody);
        Assert.Equal(0, _emailService.SuccessfulSendCount);
        Assert.Equal(0, _emailService.FailNextSends);
    }

    [Fact]
    public async Task Production_Cors_Allows_Configured_Origin_And_Preflight()
    {
        const string origin = "https://frontend.example.invalid";

        // Diagnose whether the test-host configuration reached
        // the CORS policy created during application startup.
        var corsOptions = Factory.Services
            .GetRequiredService<
                Microsoft.Extensions.Options.IOptions<
                    Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>>()
            .Value;

        var corsPolicy = corsOptions.GetPolicy("ConfiguredFrontend");

        Assert.NotNull(corsPolicy);

        Assert.True(
            corsPolicy.Origins.Contains(origin),
            "ConfiguredFrontend does not contain the expected origin. " +
            "Loaded origins: " +
            string.Join(", ", corsPolicy.Origins));

        using (var request = new HttpRequestMessage(
            HttpMethod.Get, "/api/health"))
        {
            request.Headers.Add("Origin", origin);

            using var response = await Client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            Assert.True(response.Headers.TryGetValues(
                "Access-Control-Allow-Origin", out var origins));

            Assert.Equal(origin, Assert.Single(origins!));

            Assert.False(response.Headers.Contains(
                "Access-Control-Allow-Credentials"));
        }

        // Preflight must succeed without a JWT token.
        using (var request = new HttpRequestMessage(
            HttpMethod.Options,
            $"/api/organizations/{_organizationAId}/reports/summary"))
        {
            request.Headers.Add("Origin", origin);
            request.Headers.Add(
                "Access-Control-Request-Method", "GET");
            request.Headers.Add(
                "Access-Control-Request-Headers", "authorization");

            using var response = await Client.SendAsync(request);

            Assert.Equal(
                HttpStatusCode.NoContent, response.StatusCode);

            Assert.True(response.Headers.TryGetValues(
                "Access-Control-Allow-Origin", out var origins));

            Assert.Equal(origin, Assert.Single(origins!));

            Assert.True(response.Headers.TryGetValues(
                "Access-Control-Allow-Methods", out var methods));

            Assert.Contains("GET", string.Join(",", methods!));

            Assert.True(response.Headers.TryGetValues(
                "Access-Control-Allow-Headers", out var headers));

            Assert.Contains(
                "authorization",
                string.Join(",", headers!),
                StringComparison.OrdinalIgnoreCase);

            Assert.False(response.Headers.Contains(
                "Access-Control-Allow-Credentials"));
        }
    }

    [Fact]
    public async Task Production_Cors_Rejects_Unconfigured_Origins()
    {
        const string unapprovedOrigin =
            "https://unapproved.example.invalid";

        using (var request = new HttpRequestMessage(
            HttpMethod.Get, "/api/health"))
        {
            request.Headers.Add("Origin", unapprovedOrigin);

            using var response = await Client.SendAsync(request);

            // CORS does not prevent non-browser HTTP requests.
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            // Without this header, browsers cannot read the response.
            Assert.False(response.Headers.Contains(
                "Access-Control-Allow-Origin"));

            Assert.False(response.Headers.Contains(
                "Access-Control-Allow-Credentials"));
        }

        using (var request = new HttpRequestMessage(
            HttpMethod.Options,
            $"/api/organizations/{_organizationAId}/reports/summary"))
        {
            request.Headers.Add("Origin", unapprovedOrigin);
            request.Headers.Add(
                "Access-Control-Request-Method", "GET");
            request.Headers.Add(
                "Access-Control-Request-Headers", "authorization");

            using var response = await Client.SendAsync(request);

            Assert.False(response.Headers.Contains(
                "Access-Control-Allow-Origin"));

            Assert.False(response.Headers.Contains(
                "Access-Control-Allow-Credentials"));
        }
    }

    [Fact]
    public async Task Production_UnhandledException_Returns_Safe_ProblemDetails()
    {
        var endpoint =
            $"/api/organizations/{_organizationAId}/reports/summary";

        // The fault is injected into authentication in this test host.
        // No production endpoint or production service is modified.
        _claimsTransformation.ThrowOnTransform = true;

        try
        {
            using var request = AuthorizedRequest(
                HttpMethod.Get, endpoint);

            using var response = await Client.SendAsync(request);

            Assert.Equal(
                HttpStatusCode.InternalServerError,
                response.StatusCode);

            Assert.Equal(
                "application/problem+json",
                response.Content.Headers.ContentType?.MediaType);

            var body = await response.Content.ReadAsStringAsync();

            Assert.DoesNotContain(
                FaultInjectingClaimsTransformation.SecretMarker,
                body,
                StringComparison.Ordinal);

            Assert.DoesNotContain(
                "System.InvalidOperationException",
                body,
                StringComparison.Ordinal);

            using var json = JsonDocument.Parse(body);

            Assert.Equal(
                500,
                json.RootElement.GetProperty("status").GetInt32());
        }
        finally
        {
            _claimsTransformation.ThrowOnTransform = false;
        }

        // Expected authorization failures must remain 401.
        using (var anonymous = await Client.GetAsync(endpoint))
        {
            Assert.Equal(
                HttpStatusCode.Unauthorized,
                anonymous.StatusCode);
        }

        // Expected validation failures must remain 400.
        using (var invalid = AuthorizedRequest(
            HttpMethod.Get,
            $"{endpoint}?from=2026-01-02&to=2026-01-01"))
        {
            using var response = await Client.SendAsync(invalid);

            Assert.Equal(
                HttpStatusCode.BadRequest,
                response.StatusCode);
        }
    }

    [Fact]
    public async Task Audit_Owner_Can_Read_Only_Own_Organization_Events()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            db.OrganizationAuditEvents.AddRange(
                new OrganizationAuditEvent
                {
                    OrganizationId = _organizationAId,
                    ActorUserId = _userId,
                    EventType = "AuditTestA",
                    OccurredAt = DateTime.UtcNow
                },
                new OrganizationAuditEvent
                {
                    OrganizationId = _organizationBId,
                    ActorUserId = _userId,
                    EventType = "AuditTestB",
                    OccurredAt = DateTime.UtcNow
                });

            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/audit-events");

        using var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var items = json.RootElement.GetProperty("items");
        Assert.Equal(1, items.GetArrayLength());
        Assert.Equal(
            "AuditTestA",
            items[0].GetProperty("eventType").GetString());
        Assert.Equal(
            1,
            json.RootElement.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Audit_Rejects_Cross_Tenant_Access()
    {
        using var request = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationBId}/audit-events");

        using var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Audit_Rejects_Handler_Without_ViewAuditLog_Permission()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var membership = await db.OrganizationMemberships.SingleAsync(
                m => m.OrganizationId == _organizationAId &&
                     m.UserId == _userId);

            membership.Role = "ComplaintHandler";
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/audit-events");

        using var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }


    [Fact]
    public async Task BE10_Category_And_Department_Management()
    {
        var categoryUrl = $"/api/organizations/{_organizationAId}/categories";
        var departmentUrl = $"/api/organizations/{_organizationAId}/departments";

        using var createCategory = AuthorizedRequest(HttpMethod.Post, categoryUrl);
        createCategory.Content = JsonContent.Create(new
        {
            name = "Academic Services",
            code = "ACADEMIC",
            description = "Academic complaints"
        });

        using var categoryResponse = await Client.SendAsync(createCategory);
        Assert.Equal(HttpStatusCode.Created, categoryResponse.StatusCode);

        using var categoryJson = JsonDocument.Parse(
            await categoryResponse.Content.ReadAsStringAsync());
        var categoryId = categoryJson.RootElement.GetProperty("id").GetInt32();

        using var createDepartment = AuthorizedRequest(HttpMethod.Post, departmentUrl);
        createDepartment.Content = JsonContent.Create(new
        {
            name = "Student Affairs",
            code = "STUDENT_AFFAIRS",
            description = "Student support"
        });

        using var departmentResponse = await Client.SendAsync(createDepartment);
        Assert.Equal(HttpStatusCode.Created, departmentResponse.StatusCode);

        using var departmentJson = JsonDocument.Parse(
            await departmentResponse.Content.ReadAsStringAsync());
        var departmentId = departmentJson.RootElement.GetProperty("id").GetInt32();

        using var duplicate = AuthorizedRequest(HttpMethod.Post, categoryUrl);
        duplicate.Content = JsonContent.Create(new
        {
            name = "Duplicate Academic",
            code = "ACADEMIC"
        });

        using var duplicateResponse = await Client.SendAsync(duplicate);
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);

        using var unauthorized = AuthorizedRequest(
            HttpMethod.Get, $"/api/organizations/{_organizationBId}/categories");
        using var unauthorizedResponse = await Client.SendAsync(unauthorized);
        Assert.Equal(HttpStatusCode.Forbidden, unauthorizedResponse.StatusCode);

        using var publicCategories = await Client.GetAsync(
            $"/api/public/organizations/{_organizationASlug}/categories");
        Assert.Equal(HttpStatusCode.OK, publicCategories.StatusCode);

        using var publicJson = JsonDocument.Parse(
            await publicCategories.Content.ReadAsStringAsync());
        Assert.Contains(
            publicJson.RootElement.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetInt32() == categoryId);

        using var deactivate = AuthorizedRequest(
            HttpMethod.Put, $"{departmentUrl}/{departmentId}");
        deactivate.Content = JsonContent.Create(new
        {
            name = "Student Affairs",
            code = "STUDENT_AFFAIRS",
            isActive = false
        });

        using var deactivateResponse = await Client.SendAsync(deactivate);
        Assert.Equal(HttpStatusCode.OK, deactivateResponse.StatusCode);

        using var publicDepartments = await Client.GetAsync(
            $"/api/public/organizations/{_organizationASlug}/departments");
        Assert.Equal(HttpStatusCode.OK, publicDepartments.StatusCode);

        using var departmentList = JsonDocument.Parse(
            await publicDepartments.Content.ReadAsStringAsync());
        Assert.Empty(departmentList.RootElement.GetProperty("items").EnumerateArray());

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a =>
            a.OrganizationId == _organizationAId &&
            a.EventType == "ComplaintCategoryCreated"));

        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a =>
            a.OrganizationId == _organizationAId &&
            a.EventType == "OrganizationDepartmentUpdated"));
    }

    [Fact]
    public async Task BE10_Intake_Validates_Category_And_Department_Selections()
    {
        int categoryId;
        int departmentId;
        int otherCategoryId;
        int inactiveCategoryId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var category = new ComplaintCategory
            {
                OrganizationId = _organizationAId,
                Name = "Services",
                Code = "SERVICES"
            };
            var department = new OrganizationDepartment
            {
                OrganizationId = _organizationAId,
                Name = "Support",
                Code = "SUPPORT"
            };
            var otherCategory = new ComplaintCategory
            {
                OrganizationId = _organizationBId,
                Name = "Other Tenant",
                Code = "OTHER"
            };
            var inactiveCategory = new ComplaintCategory
            {
                OrganizationId = _organizationAId,
                Name = "Inactive",
                Code = "INACTIVE",
                IsActive = false
            };

            db.ComplaintCategories.AddRange(
                category, otherCategory, inactiveCategory);
            db.OrganizationDepartments.Add(department);
            await db.SaveChangesAsync();

            categoryId = category.Id;
            departmentId = department.Id;
            otherCategoryId = otherCategory.Id;
            inactiveCategoryId = inactiveCategory.Id;
        }

        var url = $"/api/public/organizations/{_organizationASlug}/complaints";

        using (var valid = AuthorizedRequest(HttpMethod.Post, url))
        {
            valid.Content = JsonContent.Create(new
            {
                subject = "Category selection",
                description = "Configuration integration test",
                categoryId,
                departmentId
            });

            using var response = await Client.SendAsync(valid);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        using (var crossTenant = AuthorizedRequest(HttpMethod.Post, url))
        {
            crossTenant.Content = JsonContent.Create(new
            {
                subject = "Invalid category",
                description = "Cross-tenant test",
                categoryId = otherCategoryId,
                departmentId
            });

            using var response = await Client.SendAsync(crossTenant);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using (var inactive = AuthorizedRequest(HttpMethod.Post, url))
        {
            inactive.Content = JsonContent.Create(new
            {
                subject = "Inactive category",
                description = "Inactive configuration test",
                categoryId = inactiveCategoryId,
                departmentId
            });

            using var response = await Client.SendAsync(inactive);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var verificationScope = Factory.Services.CreateScope();
        var verifyDb = verificationScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        Assert.True(await verifyDb.Complaints.AnyAsync(c =>
            c.OrganizationId == _organizationAId &&
            c.Subject == "Category selection" &&
            c.CategoryId == categoryId &&
            c.DepartmentId == departmentId));
    }




    [Fact]
    public async Task BE11_Worker_Sends_And_Recovers_Expired_Lease()
    {
        long messageId;
        string recipientEmail;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            recipientEmail = (await db.Users
                .Where(u => u.Id == _userId)
                .Select(u => u.Email)
                .SingleAsync())!;

            var message = new NotificationOutboxMessage
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                RecipientUserId = _userId,
                EventType = "ComplaintAssigned",
                DeduplicationKey = $"be11-expired-{Guid.NewGuid():N}",
                CreatedAt = DateTime.UtcNow.AddMinutes(-10),
                NextAttemptAt = DateTime.UtcNow.AddMinutes(-10),
                AttemptCount = 1,
                LeaseToken = Guid.NewGuid(),
                LeaseExpiresAt = DateTime.UtcNow.AddMinutes(-5)
            };

            db.NotificationOutboxMessages.Add(message);
            await db.SaveChangesAsync();
            messageId = message.Id;
        }

        var worker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.Services.Notifications.NotificationDeliveryWorker>(
                    Factory.Services);

        await worker.ProcessPendingOnceAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var message = await db.NotificationOutboxMessages
                .AsNoTracking()
                .SingleAsync(n => n.Id == messageId);

            Assert.NotNull(message.SentAt);
            Assert.Null(message.FailedAt);
            Assert.Null(message.LeaseToken);
            Assert.Null(message.LeaseExpiresAt);
            Assert.Equal(2, message.AttemptCount);
        }

        Assert.Equal(1, _emailService.SuccessfulSendCount);
        Assert.Equal(recipientEmail, _emailService.LastRecipient);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var description = await db.Complaints
                .Where(c => c.Id == _complaintAId)
                .Select(c => c.Description)
                .SingleAsync();

            Assert.DoesNotContain(description, _emailService.LastHtmlBody);
        }

        // Completed messages must never be sent again.
        await worker.ProcessPendingOnceAsync();
        Assert.Equal(1, _emailService.SuccessfulSendCount);
    }

    [Fact]
    public async Task BE11_Worker_Retries_And_Records_Terminal_Failure()
    {
        long retryId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var message = new NotificationOutboxMessage
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                RecipientUserId = _userId,
                EventType = "ComplaintAssigned",
                DeduplicationKey = $"be11-retry-{Guid.NewGuid():N}",
                CreatedAt = DateTime.UtcNow.AddMinutes(-1),
                NextAttemptAt = DateTime.UtcNow.AddSeconds(-1)
            };

            db.NotificationOutboxMessages.Add(message);
            await db.SaveChangesAsync();
            retryId = message.Id;
        }

        var worker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.Services.Notifications.NotificationDeliveryWorker>(
                    Factory.Services);

        _emailService.FailNextSends = 1;
        await worker.ProcessPendingOnceAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var message = await db.NotificationOutboxMessages.AsNoTracking()
                .SingleAsync(n => n.Id == retryId);

            Assert.Equal(1, message.AttemptCount);
            Assert.Null(message.SentAt);
            Assert.Null(message.FailedAt);
            Assert.Equal("DeliveryFailed", message.LastErrorCode);
            Assert.Null(message.LeaseToken);
            Assert.True(message.NextAttemptAt > DateTime.UtcNow);
        }

        // A second delivery attempt succeeds after its retry becomes due.
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            await db.NotificationOutboxMessages
                .Where(n => n.Id == retryId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.NextAttemptAt,
                        DateTime.UtcNow.AddSeconds(-1)));
        }

        await worker.ProcessPendingOnceAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var message = await db.NotificationOutboxMessages.AsNoTracking()
                .SingleAsync(n => n.Id == retryId);

            Assert.Equal(2, message.AttemptCount);
            Assert.NotNull(message.SentAt);
            Assert.Null(message.FailedAt);
            Assert.Null(message.LastErrorCode);
        }

        Assert.Equal(1, _emailService.SuccessfulSendCount);

        // A failure on the fifth attempt must become terminal.
        long exhaustedId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var message = new NotificationOutboxMessage
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                RecipientUserId = _userId,
                EventType = "ComplaintStatusChanged",
                DeduplicationKey = $"be11-exhausted-{Guid.NewGuid():N}",
                CreatedAt = DateTime.UtcNow.AddHours(-1),
                NextAttemptAt = DateTime.UtcNow.AddSeconds(-1),
                AttemptCount = 4
            };

            db.NotificationOutboxMessages.Add(message);
            await db.SaveChangesAsync();
            exhaustedId = message.Id;
        }

        _emailService.FailNextSends = 1;
        await worker.ProcessPendingOnceAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var message = await db.NotificationOutboxMessages.AsNoTracking()
                .SingleAsync(n => n.Id == exhaustedId);

            Assert.Equal(5, message.AttemptCount);
            Assert.Null(message.SentAt);
            Assert.NotNull(message.FailedAt);
            Assert.Equal(
                "DeliveryAttemptsExhausted", message.LastErrorCode);
            Assert.Null(message.LeaseToken);
        }

        await worker.ProcessPendingOnceAsync();
        Assert.Equal(1, _emailService.SuccessfulSendCount);
    }

    [Fact]
    public async Task BE11_Worker_Suppresses_Ineligible_Recipients_And_Unsupported_Events()
    {
        var foreignMember = await CreateMemberAsync(
            "ComplaintHandler", _organizationBId);

        long ineligibleId;
        long unsupportedId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var now = DateTime.UtcNow;

            var ineligible = new NotificationOutboxMessage
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                RecipientUserId = foreignMember.UserId,
                EventType = "ComplaintAssigned",
                DeduplicationKey = $"be11-ineligible-{Guid.NewGuid():N}",
                CreatedAt = now,
                NextAttemptAt = now.AddSeconds(-1)
            };

            var unsupported = new NotificationOutboxMessage
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                RecipientUserId = _userId,
                EventType = "UnknownEvent",
                DeduplicationKey = $"be11-unsupported-{Guid.NewGuid():N}",
                CreatedAt = now,
                NextAttemptAt = now.AddSeconds(-1)
            };

            db.NotificationOutboxMessages.AddRange(
                ineligible, unsupported);
            await db.SaveChangesAsync();

            ineligibleId = ineligible.Id;
            unsupportedId = unsupported.Id;
        }

        var worker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.Services.Notifications.NotificationDeliveryWorker>(
                    Factory.Services);

        await worker.ProcessPendingOnceAsync();

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var ineligibleResult = await verifyDb.NotificationOutboxMessages
            .AsNoTracking().SingleAsync(n => n.Id == ineligibleId);

        var unsupportedResult = await verifyDb.NotificationOutboxMessages
            .AsNoTracking().SingleAsync(n => n.Id == unsupportedId);

        Assert.Equal(
            "RecipientIneligible", ineligibleResult.LastErrorCode);
        Assert.Equal(
            "UnsupportedEvent", unsupportedResult.LastErrorCode);

        Assert.NotNull(ineligibleResult.FailedAt);
        Assert.NotNull(unsupportedResult.FailedAt);
        Assert.Null(ineligibleResult.SentAt);
        Assert.Null(unsupportedResult.SentAt);
        Assert.Equal(0, _emailService.SuccessfulSendCount);
    }




    [Fact]
    public async Task BE12_Submission_Creates_Immutable_Sla_Deadline_Snapshot()
    {
        var policyEndpoint =
            $"/api/organizations/{_organizationAId}/sla-policy";

        async Task UpdatePolicyAsync(
            int responseMinutes,
            int resolutionMinutes,
            bool active)
        {
            using var request = AuthorizedRequest(
                HttpMethod.Put, policyEndpoint);

            request.Content = JsonContent.Create(new
            {
                responseTargetMinutes = responseMinutes,
                resolutionTargetMinutes = resolutionMinutes,
                isActive = active
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        async Task<int> SubmitAsync(string subject)
        {
            using var request = AuthorizedRequest(
                HttpMethod.Post,
                $"/api/organizations/{_organizationAId}/complaints");

            request.Content = JsonContent.Create(new
            {
                subject,
                description = "BE-12 automatic SLA deadline test"
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            return json.RootElement.GetProperty("id").GetInt32();
        }

        await UpdatePolicyAsync(60, 1440, true);

        var firstComplaintId = await SubmitAsync(
            "BE12 original policy snapshot");

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var complaint = await db.Complaints.AsNoTracking()
                .SingleAsync(c => c.Id == firstComplaintId);

            var sla = await db.ComplaintSlas.AsNoTracking()
                .SingleAsync(s =>
                    s.ComplaintId == firstComplaintId &&
                    s.OrganizationId == _organizationAId);

            Assert.Equal(1, sla.CycleNumber);
            Assert.Equal(60, sla.ResponseTargetMinutes);
            Assert.Equal(1440, sla.ResolutionTargetMinutes);
            Assert.Equal(complaint.SubmittedAt, sla.StartedAt);
            Assert.Equal(
                complaint.SubmittedAt.AddMinutes(60),
                sla.ResponseDueAt);
            Assert.Equal(
                complaint.SubmittedAt.AddMinutes(1440),
                sla.ResolutionDueAt);

            Assert.Null(sla.FirstResponseAt);
            Assert.Null(sla.ResolvedAt);
            Assert.Null(sla.EndedAt);
        }

        // Changing the policy must affect only future SLA cycles.
        await UpdatePolicyAsync(120, 2880, true);

        var secondComplaintId = await SubmitAsync(
            "BE12 updated policy snapshot");

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var first = await db.ComplaintSlas.AsNoTracking()
                .SingleAsync(s => s.ComplaintId == firstComplaintId);

            var second = await db.ComplaintSlas.AsNoTracking()
                .SingleAsync(s => s.ComplaintId == secondComplaintId);

            Assert.Equal(60, first.ResponseTargetMinutes);
            Assert.Equal(1440, first.ResolutionTargetMinutes);

            Assert.Equal(120, second.ResponseTargetMinutes);
            Assert.Equal(2880, second.ResolutionTargetMinutes);
            Assert.Equal(
                second.StartedAt.AddMinutes(120),
                second.ResponseDueAt);
            Assert.Equal(
                second.StartedAt.AddMinutes(2880),
                second.ResolutionDueAt);
        }

        // A disabled policy must not create new SLA cycles.
        await UpdatePolicyAsync(120, 2880, false);

        var thirdComplaintId = await SubmitAsync(
            "BE12 disabled policy submission");

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            Assert.True(await db.Complaints.AnyAsync(
                c => c.Id == thirdComplaintId));

            Assert.False(await db.ComplaintSlas.AnyAsync(
                s => s.ComplaintId == thirdComplaintId));

            Assert.Equal(2, await db.ComplaintSlas.CountAsync(
                s => s.OrganizationId == _organizationAId));
        }
    }

    [Fact]
    public async Task BE12_Submission_Without_Sla_Policy_Remains_Valid()
    {
        using var request = AuthorizedRequest(
            HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/complaints");

        request.Content = JsonContent.Create(new
        {
            subject = "BE12 complaint without SLA policy",
            description = "Submission must remain backward compatible"
        });

        using var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var complaintId = json.RootElement
            .GetProperty("id").GetInt32();

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        Assert.True(await db.Complaints.AnyAsync(
            c => c.Id == complaintId &&
                 c.OrganizationId == _organizationAId));

        Assert.False(await db.ComplaintSlas.AnyAsync(
            s => s.ComplaintId == complaintId));
    }


    [Fact]
    public async Task BE12_FirstResponse_Records_Only_First_Public_Staff_Reply()
    {
        long slaId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var policy = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId,
                IsActive = true,
                ResponseTargetMinutes = 60,
                ResolutionTargetMinutes = 1440
            };

            db.OrganizationSlaPolicies.Add(policy);
            await db.SaveChangesAsync();

            var complaint = await db.Complaints
                .AsNoTracking()
                .SingleAsync(c => c.Id == _complaintAId);

            var sla = new ComplaintSla
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                PolicyId = policy.Id,
                CycleNumber = 1,
                ResponseTargetMinutes = 60,
                ResolutionTargetMinutes = 1440,
                StartedAt = complaint.SubmittedAt,
                ResponseDueAt = complaint.SubmittedAt.AddMinutes(60),
                ResolutionDueAt = complaint.SubmittedAt.AddMinutes(1440)
            };

            db.ComplaintSlas.Add(sla);
            await db.SaveChangesAsync();

            slaId = sla.Id;
        }

        var endpoint =
            $"/api/organizations/{_organizationAId}/complaints/" +
            $"{_complaintAId}/messages";

        async Task<DateTime> SendMessageAsync(
            string messageType, string body)
        {
            using var request = AuthorizedRequest(
                HttpMethod.Post, endpoint);

            request.Content = JsonContent.Create(new
            {
                messageType,
                body
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            return json.RootElement
                .GetProperty("createdAt")
                .GetDateTime();
        }

        async Task<DateTime?> ReadFirstResponseAsync()
        {
            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            return await db.ComplaintSlas
                .AsNoTracking()
                .Where(s => s.Id == slaId)
                .Select(s => s.FirstResponseAt)
                .SingleAsync();
        }

        await SendMessageAsync(
            "InternalNote", "Internal investigation started.");

        Assert.Null(await ReadFirstResponseAsync());

        var firstReplyAt = await SendMessageAsync(
            "PublicReply", "We are reviewing the complaint.");

        Assert.Equal(
            firstReplyAt,
            await ReadFirstResponseAsync());

        var secondReplyAt = await SendMessageAsync(
            "PublicReply", "The review is continuing.");

        Assert.Equal(
            firstReplyAt,
            await ReadFirstResponseAsync());

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        Assert.Equal(3, await verifyDb.ComplaintMessages.CountAsync(
            m => m.OrganizationId == _organizationAId &&
                 m.ComplaintId == _complaintAId));

        Assert.Equal(1, await verifyDb.ComplaintSlas.CountAsync(
            s => s.ComplaintId == _complaintAId));

        // Both public messages were persisted even though the
        // response SLA timestamp was written only once.
        Assert.True(secondReplyAt >= firstReplyAt);
    }

    [Fact]
    public async Task BE12_FirstResponse_Without_Sla_Does_Not_Block_Communication()
    {
        var endpoint =
            $"/api/organizations/{_organizationAId}/complaints/" +
            $"{_complaintAId}/messages";

        using var request = AuthorizedRequest(
            HttpMethod.Post, endpoint);

        request.Content = JsonContent.Create(new
        {
            messageType = "PublicReply",
            body = "A response for a complaint without an SLA policy."
        });

        using var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        Assert.True(await db.ComplaintMessages.AnyAsync(m =>
            m.OrganizationId == _organizationAId &&
            m.ComplaintId == _complaintAId &&
            m.MessageType == "PublicReply"));

        Assert.False(await db.ComplaintSlas.AnyAsync(
            s => s.ComplaintId == _complaintAId));
    }


    [Fact]
    public async Task BE12_SlaLifecycle_Resolve_Close_Reopen_Preserves_Cycles()
    {
        long firstCycleId;
        int workflowId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var policy = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId,
                IsActive = true,
                ResponseTargetMinutes = 60,
                ResolutionTargetMinutes = 1440
            };

            var workflow = new WorkflowDefinition
            {
                OrganizationId = _organizationAId,
                Name = "BE12 SLA lifecycle workflow",
                IsActive = true
            };

            db.OrganizationSlaPolicies.Add(policy);
            db.WorkflowDefinitions.Add(workflow);
            await db.SaveChangesAsync();

            workflowId = workflow.Id;

            var active = new WorkflowState
            {
                WorkflowDefinitionId = workflow.Id,
                Name = "In Progress",
                Code = "BE12_IN_PROGRESS",
                IsInitial = true,
                LifecycleStage = "Active"
            };

            var resolved = new WorkflowState
            {
                WorkflowDefinitionId = workflow.Id,
                Name = "Resolved",
                Code = "BE12_RESOLVED",
                LifecycleStage = "Resolved"
            };

            var closed = new WorkflowState
            {
                WorkflowDefinitionId = workflow.Id,
                Name = "Closed",
                Code = "BE12_CLOSED",
                IsFinal = true,
                LifecycleStage = "Closed"
            };

            db.WorkflowStates.AddRange(active, resolved, closed);
            await db.SaveChangesAsync();

            db.WorkflowTransitions.AddRange(
                new WorkflowTransition
                {
                    WorkflowDefinitionId = workflow.Id,
                    FromStateId = active.Id,
                    ToStateId = resolved.Id,
                    Name = "Resolve"
                },
                new WorkflowTransition
                {
                    WorkflowDefinitionId = workflow.Id,
                    FromStateId = resolved.Id,
                    ToStateId = closed.Id,
                    Name = "Close"
                },
                new WorkflowTransition
                {
                    WorkflowDefinitionId = workflow.Id,
                    FromStateId = closed.Id,
                    ToStateId = active.Id,
                    Name = "Reopen"
                },
                new WorkflowTransition
                {
                    WorkflowDefinitionId = workflow.Id,
                    FromStateId = resolved.Id,
                    ToStateId = active.Id,
                    Name = "Reopen resolved"
                });

            var complaint = await db.Complaints
                .SingleAsync(c => c.Id == _complaintAId);

            complaint.WorkflowStateId = active.Id;
            complaint.Status = active.Name;

            db.ComplaintSlas.Add(new ComplaintSla
            {
                OrganizationId = _organizationAId,
                ComplaintId = complaint.Id,
                PolicyId = policy.Id,
                CycleNumber = 1,
                ResponseTargetMinutes = 60,
                ResolutionTargetMinutes = 1440,
                StartedAt = complaint.SubmittedAt,
                ResponseDueAt = complaint.SubmittedAt.AddMinutes(60),
                ResolutionDueAt = complaint.SubmittedAt.AddMinutes(1440)
            });

            await db.SaveChangesAsync();

            firstCycleId = await db.ComplaintSlas
                .Where(s => s.ComplaintId == _complaintAId)
                .Select(s => s.Id)
                .SingleAsync();
        }

        var endpoint =
            $"/api/organizations/{_organizationAId}/complaints/" +
            $"{_complaintAId}/status";

        async Task TransitionAsync(
            string status,
            string? summary = null,
            string? reason = null)
        {
            using var request = AuthorizedRequest(
                HttpMethod.Patch, endpoint);

            request.Content = JsonContent.Create(new
            {
                status,
                resolutionSummary = summary,
                reason
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        // Resolving completes the first SLA cycle.
        await TransitionAsync(
            "BE12_RESOLVED",
            summary: "The issue has been addressed.");

        DateTime firstResolutionAt;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var cycle = await db.ComplaintSlas
                .AsNoTracking()
                .SingleAsync(s => s.Id == firstCycleId);

            Assert.NotNull(cycle.ResolvedAt);
            Assert.Equal(cycle.ResolvedAt, cycle.EndedAt);
            Assert.Equal(60, cycle.ResponseTargetMinutes);
            Assert.Equal(1440, cycle.ResolutionTargetMinutes);

            firstResolutionAt = cycle.ResolvedAt!.Value;
        }

        // Closing an already resolved complaint does not create a cycle.
        await TransitionAsync("BE12_CLOSED");

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            Assert.Equal(1, await db.ComplaintSlas.CountAsync(
                s => s.ComplaintId == _complaintAId));
        }

        // Change the policy before reopening.
        using (var request = AuthorizedRequest(
            HttpMethod.Put,
            $"/api/organizations/{_organizationAId}/sla-policy"))
        {
            request.Content = JsonContent.Create(new
            {
                responseTargetMinutes = 120,
                resolutionTargetMinutes = 2880,
                isActive = true
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        // Reopening must create cycle 2 with the updated policy.
        await TransitionAsync(
            "BE12_IN_PROGRESS",
            reason: "The problem occurred again.");

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var cycles = await db.ComplaintSlas
                .AsNoTracking()
                .Where(s =>
                    s.OrganizationId == _organizationAId &&
                    s.ComplaintId == _complaintAId)
                .OrderBy(s => s.CycleNumber)
                .ToListAsync();

            Assert.Equal(2, cycles.Count);

            var original = cycles[0];
            var reopened = cycles[1];

            Assert.Equal(firstCycleId, original.Id);
            Assert.Equal(1, original.CycleNumber);
            Assert.Equal(firstResolutionAt, original.ResolvedAt);
            Assert.Equal(firstResolutionAt, original.EndedAt);
            Assert.Equal(60, original.ResponseTargetMinutes);
            Assert.Equal(1440, original.ResolutionTargetMinutes);

            Assert.Equal(2, reopened.CycleNumber);
            Assert.Equal(120, reopened.ResponseTargetMinutes);
            Assert.Equal(2880, reopened.ResolutionTargetMinutes);
            Assert.Equal(
                reopened.StartedAt.AddMinutes(120),
                reopened.ResponseDueAt);
            Assert.Equal(
                reopened.StartedAt.AddMinutes(2880),
                reopened.ResolutionDueAt);
            Assert.Null(reopened.ResolvedAt);
            Assert.Null(reopened.EndedAt);

            Assert.True(reopened.StartedAt >= firstResolutionAt);

            Assert.Equal(workflowId,
                await db.WorkflowStates
                    .Where(s => s.Id ==
                        db.Complaints
                            .Where(c => c.Id == _complaintAId)
                            .Select(c => c.WorkflowStateId)
                            .Single())
                    .Select(s => s.WorkflowDefinitionId)
                    .SingleAsync());
        }

        // Disable the policy. The active cycle can still complete,
        // but no third cycle should be created on the next reopening.
        using (var request = AuthorizedRequest(
            HttpMethod.Put,
            $"/api/organizations/{_organizationAId}/sla-policy"))
        {
            request.Content = JsonContent.Create(new
            {
                responseTargetMinutes = 120,
                resolutionTargetMinutes = 2880,
                isActive = false
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await TransitionAsync(
            "BE12_RESOLVED",
            summary: "The reopened issue was resolved.");

        await TransitionAsync(
            "BE12_IN_PROGRESS",
            reason: "The issue returned again.");

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var finalCycles = await verifyDb.ComplaintSlas
            .AsNoTracking()
            .Where(s => s.ComplaintId == _complaintAId)
            .OrderBy(s => s.CycleNumber)
            .ToListAsync();

        Assert.Equal(2, finalCycles.Count);
        Assert.NotNull(finalCycles[0].ResolvedAt);
        Assert.NotNull(finalCycles[1].ResolvedAt);
        Assert.NotNull(finalCycles[1].EndedAt);
    }



    [Fact]
    public async Task BE12_Escalation_Does_Not_Flag_Early_Completed_Cycle()
    {
        long cycleId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var policy = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId,
                IsActive = true,
                ResponseTargetMinutes = 60,
                ResolutionTargetMinutes = 120
            };

            db.OrganizationSlaPolicies.Add(policy);
            await db.SaveChangesAsync();

            var startedAt = DateTime.UtcNow.AddHours(-4);
            var completedAt = startedAt.AddMinutes(30);

            var cycle = new ComplaintSla
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                PolicyId = policy.Id,
                CycleNumber = 1,
                ResponseTargetMinutes = 60,
                ResolutionTargetMinutes = 120,
                StartedAt = startedAt,
                ResponseDueAt = startedAt.AddMinutes(60),
                ResolutionDueAt = startedAt.AddMinutes(120),

                // Complaint completed before either deadline.
                // No public staff reply was needed before completion.
                FirstResponseAt = null,
                ResolvedAt = completedAt,
                EndedAt = completedAt
            };

            db.ComplaintSlas.Add(cycle);
            await db.SaveChangesAsync();

            cycleId = cycle.Id;
        }

        var worker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.Services.Sla.SlaEscalationWorker>(
                    Factory.Services);

        await worker.ProcessPendingOnceAsync();
        await worker.ProcessPendingOnceAsync();

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var cycleResult = await verifyDb.ComplaintSlas
            .AsNoTracking()
            .SingleAsync(s => s.Id == cycleId);

        Assert.True(cycleResult.EndedAt < cycleResult.ResponseDueAt);
        Assert.True(cycleResult.EndedAt < cycleResult.ResolutionDueAt);

        Assert.False(await verifyDb.ComplaintSlaEscalations.AnyAsync(
            e => e.ComplaintSlaId == cycleId));

        Assert.False(await verifyDb.NotificationOutboxMessages.AnyAsync(
            n => n.ComplaintId == _complaintAId &&
                 (n.EventType == "SlaResponseOverdue" ||
                  n.EventType == "SlaResolutionOverdue")));

        Assert.Equal(0, _emailService.SuccessfulSendCount);
    }


    [Fact]
    public async Task BE12_Escalation_Timely_Milestones_Do_Not_Escalate()
    {
        long cycleId;

        using (var setupScope = Factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var policy = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId,
                IsActive = true,
                ResponseTargetMinutes = 30,
                ResolutionTargetMinutes = 60
            };

            db.OrganizationSlaPolicies.Add(policy);
            await db.SaveChangesAsync();

            var started = DateTime.UtcNow.AddHours(-3);

            var cycle = new ComplaintSla
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                PolicyId = policy.Id,
                CycleNumber = 1,
                ResponseTargetMinutes = 30,
                ResolutionTargetMinutes = 60,
                StartedAt = started,
                ResponseDueAt = started.AddMinutes(30),
                ResolutionDueAt = started.AddMinutes(60),
                FirstResponseAt = started.AddMinutes(10),
                ResolvedAt = started.AddMinutes(45),
                EndedAt = started.AddMinutes(45)
            };

            db.ComplaintSlas.Add(cycle);
            await db.SaveChangesAsync();
            cycleId = cycle.Id;
        }

        var worker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.Services.Sla.SlaEscalationWorker>(
                    Factory.Services);

        await worker.ProcessPendingOnceAsync();

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        Assert.Equal(0, await verifyDb.ComplaintSlaEscalations
            .CountAsync(e => e.ComplaintSlaId == cycleId));

        Assert.Equal(0, await verifyDb.NotificationOutboxMessages
            .CountAsync(n =>
                n.ComplaintId == _complaintAId &&
                (n.EventType == "SlaResponseOverdue" ||
                 n.EventType == "SlaResolutionOverdue")));
    }

    [Fact]
    public async Task BE12_Escalation_Timely_Response_Only_Resolution_Escalates()
    {
        long cycleId;

        using (var setupScope = Factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var policy = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId,
                IsActive = true,
                ResponseTargetMinutes = 30,
                ResolutionTargetMinutes = 60
            };

            db.OrganizationSlaPolicies.Add(policy);
            await db.SaveChangesAsync();

            var started = DateTime.UtcNow.AddHours(-3);

            var cycle = new ComplaintSla
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                PolicyId = policy.Id,
                CycleNumber = 1,
                ResponseTargetMinutes = 30,
                ResolutionTargetMinutes = 60,
                StartedAt = started,
                ResponseDueAt = started.AddMinutes(30),
                ResolutionDueAt = started.AddMinutes(60),
                FirstResponseAt = started.AddMinutes(15)
            };

            db.ComplaintSlas.Add(cycle);
            await db.SaveChangesAsync();
            cycleId = cycle.Id;
        }

        var worker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.Services.Sla.SlaEscalationWorker>(
                    Factory.Services);

        await worker.ProcessPendingOnceAsync();
        await worker.ProcessPendingOnceAsync();

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var escalations = await verifyDb.ComplaintSlaEscalations
            .AsNoTracking()
            .Where(e => e.ComplaintSlaId == cycleId)
            .ToListAsync();

        var onlyEscalation = Assert.Single(escalations);
        Assert.Equal("Resolution", onlyEscalation.DeadlineType);

        var notifications = await verifyDb.NotificationOutboxMessages
            .AsNoTracking()
            .Where(n =>
                n.ComplaintId == _complaintAId &&
                (n.EventType == "SlaResponseOverdue" ||
                 n.EventType == "SlaResolutionOverdue"))
            .ToListAsync();

        var onlyNotification = Assert.Single(notifications);
        Assert.Equal("SlaResolutionOverdue",
            onlyNotification.EventType);
    }


    [Fact]
    public async Task BE12_Concurrency_Simultaneous_Escalation_Processors_Do_Not_Duplicate()
    {
        long cycleId;

        using (var setupScope = Factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var policy = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId,
                IsActive = true,
                ResponseTargetMinutes = 30,
                ResolutionTargetMinutes = 60
            };

            db.OrganizationSlaPolicies.Add(policy);
            await db.SaveChangesAsync();

            var started = DateTime.UtcNow.AddHours(-3);

            var cycle = new ComplaintSla
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                PolicyId = policy.Id,
                CycleNumber = 1,
                ResponseTargetMinutes = 30,
                ResolutionTargetMinutes = 60,
                StartedAt = started,
                ResponseDueAt = started.AddMinutes(30),
                ResolutionDueAt = started.AddMinutes(60)
            };

            db.ComplaintSlas.Add(cycle);
            await db.SaveChangesAsync();

            cycleId = cycle.Id;
        }

        var firstWorker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.Services.Sla.SlaEscalationWorker>(
                    Factory.Services);

        var secondWorker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.Services.Sla.SlaEscalationWorker>(
                    Factory.Services);

        // Both processors independently discover pending cycles.
        await Task.WhenAll(
            firstWorker.ProcessPendingOnceAsync(),
            secondWorker.ProcessPendingOnceAsync());

        // Verify the state remains stable on subsequent processing.
        await firstWorker.ProcessPendingOnceAsync();

        using var verifyScope = Factory.Services.CreateScope();

        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var escalations = await verifyDb.ComplaintSlaEscalations
            .AsNoTracking()
            .Where(e => e.ComplaintSlaId == cycleId)
            .OrderBy(e => e.DeadlineType)
            .ToListAsync();

        Assert.Equal(2, escalations.Count);

        Assert.Equal(
            new[] { "Resolution", "Response" },
            escalations.Select(e => e.DeadlineType).ToArray());

        Assert.All(escalations, e =>
        {
            Assert.Equal(_organizationAId, e.OrganizationId);
            Assert.Equal(_complaintAId, e.ComplaintId);
            Assert.NotNull(e.NotificationQueuedAt);
        });

        var notifications = await verifyDb.NotificationOutboxMessages
            .AsNoTracking()
            .Where(n =>
                n.OrganizationId == _organizationAId &&
                n.ComplaintId == _complaintAId &&
                (n.EventType == "SlaResponseOverdue" ||
                 n.EventType == "SlaResolutionOverdue"))
            .ToListAsync();

        Assert.Equal(2, notifications.Count);

        Assert.Contains(notifications,
            n => n.EventType == "SlaResponseOverdue");

        Assert.Contains(notifications,
            n => n.EventType == "SlaResolutionOverdue");

        Assert.All(notifications,
            n => Assert.Equal(_userId, n.RecipientUserId));

        Assert.Equal(
            notifications.Count,
            notifications.Select(n => n.DeduplicationKey)
                .Distinct()
                .Count());
    }

    [Fact]
    public async Task BE12_Escalation_Records_Breaches_And_Delivers_Once()
    {
        long cycleId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var policy = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId,
                IsActive = true,
                ResponseTargetMinutes = 30,
                ResolutionTargetMinutes = 60
            };

            db.OrganizationSlaPolicies.Add(policy);
            await db.SaveChangesAsync();

            var startedAt = DateTime.UtcNow.AddHours(-3);

            var cycle = new ComplaintSla
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                PolicyId = policy.Id,
                CycleNumber = 1,
                ResponseTargetMinutes = 30,
                ResolutionTargetMinutes = 60,
                StartedAt = startedAt,
                ResponseDueAt = startedAt.AddMinutes(30),
                ResolutionDueAt = startedAt.AddMinutes(60)
            };

            db.ComplaintSlas.Add(cycle);
            await db.SaveChangesAsync();
            cycleId = cycle.Id;
        }

        var escalationWorker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.Services.Sla.SlaEscalationWorker>(
                    Factory.Services);

        await escalationWorker.ProcessPendingOnceAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var escalations = await db.ComplaintSlaEscalations
                .AsNoTracking()
                .Where(e => e.ComplaintSlaId == cycleId)
                .OrderBy(e => e.DeadlineType)
                .ToListAsync();

            Assert.Equal(2, escalations.Count);
            Assert.Contains(escalations,
                e => e.DeadlineType == "Response");
            Assert.Contains(escalations,
                e => e.DeadlineType == "Resolution");

            Assert.All(escalations, e =>
            {
                Assert.Equal(_organizationAId, e.OrganizationId);
                Assert.Equal(_complaintAId, e.ComplaintId);
                Assert.NotNull(e.NotificationQueuedAt);
            });

            var messages = await db.NotificationOutboxMessages
                .AsNoTracking()
                .Where(n => n.ComplaintId == _complaintAId &&
                    (n.EventType == "SlaResponseOverdue" ||
                     n.EventType == "SlaResolutionOverdue"))
                .ToListAsync();

            Assert.Equal(2, messages.Count);
            Assert.All(messages,
                n => Assert.Equal(_userId, n.RecipientUserId));

            Assert.Equal(2, messages
                .Select(n => n.DeduplicationKey)
                .Distinct().Count());
        }

        // Running again must create neither additional escalation
        // records nor additional notification outbox messages.
        await escalationWorker.ProcessPendingOnceAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            Assert.Equal(2, await db.ComplaintSlaEscalations
                .CountAsync(e => e.ComplaintSlaId == cycleId));

            Assert.Equal(2, await db.NotificationOutboxMessages
                .CountAsync(n => n.ComplaintId == _complaintAId &&
                    (n.EventType == "SlaResponseOverdue" ||
                     n.EventType == "SlaResolutionOverdue")));
        }

        // Deliver the queued escalation emails through the
        // existing BE-11 notification delivery processor.
        var deliveryWorker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.Services.Notifications.NotificationDeliveryWorker>(
                    Factory.Services);

        await deliveryWorker.ProcessPendingOnceAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var messages = await db.NotificationOutboxMessages
                .AsNoTracking()
                .Where(n => n.ComplaintId == _complaintAId &&
                    (n.EventType == "SlaResponseOverdue" ||
                     n.EventType == "SlaResolutionOverdue"))
                .ToListAsync();

            Assert.Equal(2, messages.Count);
            Assert.All(messages, n =>
            {
                Assert.NotNull(n.SentAt);
                Assert.Null(n.FailedAt);
                Assert.Equal(1, n.AttemptCount);
            });
        }

        Assert.Equal(2, _emailService.SuccessfulSendCount);

        await deliveryWorker.ProcessPendingOnceAsync();
        Assert.Equal(2, _emailService.SuccessfulSendCount);
    }

    [Fact]
    public async Task BE12_Escalation_Preserves_Historical_Late_Breaches()
    {
        long cycleId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var policy = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId,
                IsActive = true,
                ResponseTargetMinutes = 30,
                ResolutionTargetMinutes = 60
            };

            db.OrganizationSlaPolicies.Add(policy);
            await db.SaveChangesAsync();

            var startedAt = DateTime.UtcNow.AddHours(-4);

            var cycle = new ComplaintSla
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                PolicyId = policy.Id,
                CycleNumber = 1,
                ResponseTargetMinutes = 30,
                ResolutionTargetMinutes = 60,
                StartedAt = startedAt,
                ResponseDueAt = startedAt.AddMinutes(30),
                ResolutionDueAt = startedAt.AddMinutes(60),

                // Both milestones happened, but after their deadlines.
                FirstResponseAt = startedAt.AddMinutes(45),
                ResolvedAt = startedAt.AddMinutes(90),
                EndedAt = startedAt.AddMinutes(90)
            };

            db.ComplaintSlas.Add(cycle);
            await db.SaveChangesAsync();
            cycleId = cycle.Id;
        }

        var worker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.Services.Sla.SlaEscalationWorker>(
                    Factory.Services);

        await worker.ProcessPendingOnceAsync();
        await worker.ProcessPendingOnceAsync();

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var escalations = await verifyDb.ComplaintSlaEscalations
            .AsNoTracking()
            .Where(e => e.ComplaintSlaId == cycleId)
            .ToListAsync();

        Assert.Equal(2, escalations.Count);

        Assert.Contains(escalations,
            e => e.DeadlineType == "Response");
        Assert.Contains(escalations,
            e => e.DeadlineType == "Resolution");

        Assert.All(escalations,
            e => Assert.Null(e.NotificationQueuedAt));

        Assert.False(await verifyDb.NotificationOutboxMessages.AnyAsync(n =>
            n.ComplaintId == _complaintAId &&
            (n.EventType == "SlaResponseOverdue" ||
             n.EventType == "SlaResolutionOverdue")));

        Assert.Equal(0, _emailService.SuccessfulSendCount);
    }


    [Fact]
    public async Task BE12_SlaVisibility_Returns_Cycles_And_Escalations()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var policy = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId,
                IsActive = true,
                ResponseTargetMinutes = 60,
                ResolutionTargetMinutes = 120
            };

            db.OrganizationSlaPolicies.Add(policy);
            await db.SaveChangesAsync();

            var startedAt = DateTime.UtcNow.AddHours(-4);

            var first = new ComplaintSla
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                PolicyId = policy.Id,
                CycleNumber = 1,
                ResponseTargetMinutes = 60,
                ResolutionTargetMinutes = 120,
                StartedAt = startedAt,
                ResponseDueAt = startedAt.AddMinutes(60),
                ResolutionDueAt = startedAt.AddMinutes(120),
                FirstResponseAt = startedAt.AddMinutes(70),
                ResolvedAt = startedAt.AddMinutes(150),
                EndedAt = startedAt.AddMinutes(150)
            };

            var secondStart = startedAt.AddMinutes(160);

            var second = new ComplaintSla
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                PolicyId = policy.Id,
                CycleNumber = 2,
                ResponseTargetMinutes = 60,
                ResolutionTargetMinutes = 120,
                StartedAt = secondStart,
                ResponseDueAt = secondStart.AddMinutes(60),
                ResolutionDueAt = secondStart.AddMinutes(120)
            };

            db.ComplaintSlas.AddRange(first, second);
            await db.SaveChangesAsync();

            db.ComplaintSlaEscalations.Add(new ComplaintSlaEscalation
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                ComplaintSlaId = first.Id,
                DeadlineType = "Response",
                DueAt = first.ResponseDueAt,
                EscalatedAt = first.ResponseDueAt.AddMinutes(10)
            });

            await db.SaveChangesAsync();
        }

        var endpoint =
            $"/api/organizations/{_organizationAId}/complaints/" +
            $"{_complaintAId}/sla";

        using var request = AuthorizedRequest(
            HttpMethod.Get, endpoint);

        using var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var root = document.RootElement;

        Assert.True(root.GetProperty("hasSla").GetBoolean());

        var cycles = root.GetProperty("cycles")
            .EnumerateArray().ToList();

        Assert.Equal(2, cycles.Count);
        Assert.Equal(1,
            cycles[0].GetProperty("cycleNumber").GetInt32());
        Assert.Equal(2,
            cycles[1].GetProperty("cycleNumber").GetInt32());

        Assert.False(cycles[0]
            .GetProperty("isCurrent").GetBoolean());
        Assert.True(cycles[1]
            .GetProperty("isCurrent").GetBoolean());

        Assert.True(cycles[0]
            .GetProperty("responseOverdue").GetBoolean());
        Assert.True(cycles[0]
            .GetProperty("resolutionOverdue").GetBoolean());

        var escalations = cycles[0]
            .GetProperty("escalations")
            .EnumerateArray().ToList();

        Assert.Single(escalations);
        Assert.Equal("Response",
            escalations[0].GetProperty("deadlineType").GetString());

        Assert.Empty(cycles[1]
            .GetProperty("escalations").EnumerateArray());

        // The SLA endpoint must not expose complaint content
        // or notification recipient information.
        var body = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain("description", body,
            StringComparison.OrdinalIgnoreCase);

        Assert.DoesNotContain("recipientUserId", body,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BE12_SlaVisibility_Enforces_Complaint_Access()
    {
        var endpoint =
            $"/api/organizations/{_organizationAId}/complaints/" +
            $"{_complaintAId}/sla";

        var handler = await CreateMemberAsync(
            "ComplaintHandler", _organizationAId);

        var complainant = await CreateMemberAsync(
            "Complainant", _organizationAId);

        // An authorized Owner sees a valid complaint without an SLA.
        using (var ownerRequest = AuthorizedRequest(
            HttpMethod.Get, endpoint))
        {
            using var response = await Client.SendAsync(ownerRequest);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.False(json.RootElement
                .GetProperty("hasSla").GetBoolean());

            Assert.Empty(json.RootElement
                .GetProperty("cycles").EnumerateArray());
        }

        // Handler is not assigned to the complaint.
        using (var handlerRequest = AuthorizedRequestAs(
            handler.UserId, HttpMethod.Get, endpoint))
        {
            using var response = await Client.SendAsync(handlerRequest);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        // This complainant did not submit the complaint.
        using (var complainantRequest = AuthorizedRequestAs(
            complainant.UserId, HttpMethod.Get, endpoint))
        {
            using var response = await Client.SendAsync(complainantRequest);

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        // The Owner of organization A cannot inspect organization B.
        using (var crossTenant = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationBId}/complaints/" +
            $"{_complaintBId}/sla"))
        {
            using var response = await Client.SendAsync(crossTenant);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        using var anonymous = await Client.GetAsync(endpoint);

        Assert.Equal(HttpStatusCode.Unauthorized,
            anonymous.StatusCode);
    }


    [Fact]
    public async Task BE12_Concurrency_Simultaneous_Public_Replies_Preserve_First_Response()
    {
        long cycleId;

        using (var setupScope = Factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var policy = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId,
                IsActive = true,
                ResponseTargetMinutes = 60,
                ResolutionTargetMinutes = 1440
            };

            db.OrganizationSlaPolicies.Add(policy);
            await db.SaveChangesAsync();

            var complaint = await db.Complaints
                .SingleAsync(c => c.Id == _complaintAId);

            var cycle = new ComplaintSla
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                PolicyId = policy.Id,
                CycleNumber = 1,
                ResponseTargetMinutes = 60,
                ResolutionTargetMinutes = 1440,
                StartedAt = complaint.SubmittedAt,
                ResponseDueAt = complaint.SubmittedAt.AddMinutes(60),
                ResolutionDueAt = complaint.SubmittedAt.AddMinutes(1440)
            };

            db.ComplaintSlas.Add(cycle);
            await db.SaveChangesAsync();
            cycleId = cycle.Id;
        }

        var endpoint =
            $"/api/organizations/{_organizationAId}/complaints/" +
            $"{_complaintAId}/messages";

        async Task<HttpStatusCode> PostReplyAsync(string body)
        {
            using var request = AuthorizedRequest(
                HttpMethod.Post, endpoint);

            request.Content = JsonContent.Create(new
            {
                messageType = "PublicReply",
                body
            });

            using var response = await Client.SendAsync(request);
            return response.StatusCode;
        }

        var results = await Task.WhenAll(
            PostReplyAsync("BE12 simultaneous reply one"),
            PostReplyAsync("BE12 simultaneous reply two"));

        Assert.All(results,
            status => Assert.Equal(HttpStatusCode.Created, status));

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var cycleResult = await verifyDb.ComplaintSlas
            .AsNoTracking()
            .SingleAsync(s => s.Id == cycleId);

        Assert.NotNull(cycleResult.FirstResponseAt);

        var replies = await verifyDb.ComplaintMessages
            .AsNoTracking()
            .Where(m =>
                m.ComplaintId == _complaintAId &&
                m.OrganizationId == _organizationAId &&
                m.MessageType == "PublicReply" &&
                (m.Body == "BE12 simultaneous reply one" ||
                 m.Body == "BE12 simultaneous reply two"))
            .OrderBy(m => m.CreatedAt)
            .ToListAsync();

        Assert.Equal(2, replies.Count);
        Assert.Equal(replies[0].CreatedAt,
            cycleResult.FirstResponseAt);

        Assert.Equal(1, await verifyDb.ComplaintSlas
            .CountAsync(s =>
                s.OrganizationId == _organizationAId &&
                s.ComplaintId == _complaintAId));
    }



    [Fact]
    public async Task BE11_Inbox_Lists_Paginates_And_Marks_Read()
    {
        long[] notificationIds;

        using (var setupScope = Factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var now = DateTime.UtcNow;

            for (var i = 0; i < 3; i++)
            {
                db.InAppNotifications.Add(new InAppNotification
                {
                    OrganizationId = _organizationAId,
                    ComplaintId = _complaintAId,
                    RecipientUserId = _userId,
                    EventType = "ComplaintAssigned",
                    DeduplicationKey =
                        $"be11:inbox:{Guid.NewGuid():N}",
                    CreatedAt = now.AddMinutes(i)
                });
            }

            await db.SaveChangesAsync();

            notificationIds = await db.InAppNotifications
                .Where(n =>
                    n.OrganizationId == _organizationAId &&
                    n.RecipientUserId == _userId)
                .OrderByDescending(n => n.Id)
                .Select(n => n.Id)
                .ToArrayAsync();

            Assert.Equal(3, notificationIds.Length);
        }

        var endpoint =
            $"/api/organizations/{_organizationAId}/notifications";

        using (var request = AuthorizedRequest(
            HttpMethod.Get, endpoint + "?limit=2"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            var root = json.RootElement;
            var items = root.GetProperty("items")
                .EnumerateArray().ToList();

            Assert.Equal(2, items.Count);
            Assert.True(root.GetProperty("hasMore").GetBoolean());

            Assert.Equal(notificationIds[0],
                items[0].GetProperty("id").GetInt64());

            Assert.Equal(notificationIds[1],
                items[1].GetProperty("id").GetInt64());

            Assert.Equal(notificationIds[1],
                root.GetProperty("nextBeforeId").GetInt64());

            Assert.False(items[0].TryGetProperty(
                "recipientUserId", out _));

            Assert.False(items[0].TryGetProperty(
                "deduplicationKey", out _));
        }

        using (var request = AuthorizedRequest(
            HttpMethod.Get,
            endpoint + $"?limit=2&beforeId={notificationIds[1]}"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            var items = json.RootElement.GetProperty("items")
                .EnumerateArray().ToList();

            var item = Assert.Single(items);

            Assert.Equal(notificationIds[2],
                item.GetProperty("id").GetInt64());

            Assert.False(json.RootElement
                .GetProperty("hasMore").GetBoolean());
        }

        using (var request = AuthorizedRequest(
            HttpMethod.Get, endpoint + "/unread-count"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.Equal(3, json.RootElement
                .GetProperty("unreadCount").GetInt32());
        }

        var markReadUrl =
            endpoint + $"/{notificationIds[0]}/read";

        DateTime firstReadAt;

        using (var request = AuthorizedRequest(
            HttpMethod.Patch, markReadUrl))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            firstReadAt = json.RootElement
                .GetProperty("readAt").GetDateTime();
        }

        // Repeated requests must preserve the original read time.
        using (var request = AuthorizedRequest(
            HttpMethod.Patch, markReadUrl))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.Equal(firstReadAt,
                json.RootElement.GetProperty("readAt").GetDateTime());
        }

        using (var request = AuthorizedRequest(
            HttpMethod.Get, endpoint + "?unreadOnly=true"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.Equal(2, json.RootElement
                .GetProperty("items").GetArrayLength());
        }

        using (var request = AuthorizedRequest(
            HttpMethod.Get, endpoint + "/unread-count"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.Equal(2, json.RootElement
                .GetProperty("unreadCount").GetInt32());
        }

        using (var invalidRequest = AuthorizedRequest(
            HttpMethod.Get, endpoint + "?limit=101"))
        using (var response = await Client.SendAsync(invalidRequest))
        {
            Assert.Equal(
                HttpStatusCode.BadRequest, response.StatusCode);
        }

        using (var invalidCursor = AuthorizedRequest(
            HttpMethod.Get, endpoint + "?beforeId=-1"))
        using (var response = await Client.SendAsync(invalidCursor))
        {
            Assert.Equal(
                HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task BE11_Inbox_Enforces_Tenant_And_Recipient_Isolation()
    {
        var handler = await CreateMemberAsync(
            "ComplaintHandler", _organizationAId);

        long notificationId;

        using (var setupScope = Factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var notification = new InAppNotification
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                RecipientUserId = _userId,
                EventType = "ComplaintSubmitted",
                DeduplicationKey =
                    $"be11:isolated:{Guid.NewGuid():N}",
                CreatedAt = DateTime.UtcNow
            };

            db.InAppNotifications.Add(notification);
            await db.SaveChangesAsync();

            notificationId = notification.Id;
        }

        var endpoint =
            $"/api/organizations/{_organizationAId}/notifications";

        using (var request = AuthorizedRequestAs(
            handler.UserId, HttpMethod.Get, endpoint))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.Empty(json.RootElement
                .GetProperty("items").EnumerateArray());
        }

        using (var request = AuthorizedRequestAs(
            handler.UserId,
            HttpMethod.Patch,
            endpoint + $"/{notificationId}/read"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.NotFound,
                response.StatusCode);
        }

        using (var request = AuthorizedRequestAs(
            handler.UserId,
            HttpMethod.Get,
            $"/api/organizations/{_organizationBId}/notifications"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.Forbidden,
                response.StatusCode);
        }

        using (var request = AuthorizedRequestAs(
            handler.UserId,
            HttpMethod.Get,
            $"/api/organizations/{_organizationBId}/notifications/unread-count"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.Forbidden,
                response.StatusCode);
        }

        using var anonymousResponse =
            await Client.GetAsync(endpoint);

        Assert.Equal(HttpStatusCode.Unauthorized,
            anonymousResponse.StatusCode);

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var saved = await verifyDb.InAppNotifications
            .AsNoTracking()
            .SingleAsync(n => n.Id == notificationId);

        Assert.Null(saved.ReadAt);
    }



    [Fact]
    public async Task BE11_SlaChannels_Defaults_Create_Both_Notifications()
    {
        long cycleId;

        using (var setupScope = Factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var policy = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId,
                IsActive = true,
                ResponseTargetMinutes = 30,
                ResolutionTargetMinutes = 60
            };

            db.OrganizationSlaPolicies.Add(policy);
            await db.SaveChangesAsync();

            var started = DateTime.UtcNow.AddHours(-3);

            var cycle = new ComplaintSla
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                PolicyId = policy.Id,
                CycleNumber = 1,
                ResponseTargetMinutes = 30,
                ResolutionTargetMinutes = 60,
                StartedAt = started,
                ResponseDueAt = started.AddMinutes(30),
                ResolutionDueAt = started.AddMinutes(60)
            };

            db.ComplaintSlas.Add(cycle);
            await db.SaveChangesAsync();

            cycleId = cycle.Id;
        }

        var worker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.Services.Sla.SlaEscalationWorker>(
                    Factory.Services);

        await worker.ProcessPendingOnceAsync();
        await worker.ProcessPendingOnceAsync();

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var escalations = await verifyDb.ComplaintSlaEscalations
            .AsNoTracking()
            .Where(e => e.ComplaintSlaId == cycleId)
            .ToListAsync();

        Assert.Equal(2, escalations.Count);
        Assert.All(escalations,
            e => Assert.NotNull(e.NotificationQueuedAt));

        var emails = await verifyDb.NotificationOutboxMessages
            .AsNoTracking()
            .Where(n =>
                n.ComplaintId == _complaintAId &&
                (n.EventType == "SlaResponseOverdue" ||
                 n.EventType == "SlaResolutionOverdue"))
            .ToListAsync();

        var inApp = await verifyDb.InAppNotifications
            .AsNoTracking()
            .Where(n =>
                n.ComplaintId == _complaintAId &&
                (n.EventType == "SlaResponseOverdue" ||
                 n.EventType == "SlaResolutionOverdue"))
            .ToListAsync();

        Assert.Equal(2, emails.Count);
        Assert.Equal(2, inApp.Count);

        Assert.All(emails,
            n => Assert.Equal(_userId, n.RecipientUserId));
        Assert.All(inApp,
            n => Assert.Equal(_userId, n.RecipientUserId));

        Assert.Equal(
            emails.Select(n => n.DeduplicationKey)
                .OrderBy(k => k),
            inApp.Select(n => n.DeduplicationKey)
                .OrderBy(k => k));
    }

    [Fact]
    public async Task BE11_SlaChannels_Both_Disabled_Still_Record_Breaches()
    {
        long cycleId;

        using (var setupScope = Factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            db.UserNotificationPreferences.Add(
                new UserNotificationPreference
                {
                    OrganizationId = _organizationAId,
                    UserId = _userId,
                    EmailEnabled = false,
                    InAppEnabled = false
                });

            var policy = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId,
                IsActive = true,
                ResponseTargetMinutes = 30,
                ResolutionTargetMinutes = 60
            };

            db.OrganizationSlaPolicies.Add(policy);
            await db.SaveChangesAsync();

            var started = DateTime.UtcNow.AddHours(-3);

            var cycle = new ComplaintSla
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                PolicyId = policy.Id,
                CycleNumber = 1,
                ResponseTargetMinutes = 30,
                ResolutionTargetMinutes = 60,
                StartedAt = started,
                ResponseDueAt = started.AddMinutes(30),
                ResolutionDueAt = started.AddMinutes(60)
            };

            db.ComplaintSlas.Add(cycle);
            await db.SaveChangesAsync();

            cycleId = cycle.Id;
        }

        var worker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.Services.Sla.SlaEscalationWorker>(
                    Factory.Services);

        await worker.ProcessPendingOnceAsync();
        await worker.ProcessPendingOnceAsync();

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var escalations = await verifyDb.ComplaintSlaEscalations
            .AsNoTracking()
            .Where(e => e.ComplaintSlaId == cycleId)
            .ToListAsync();

        Assert.Equal(2, escalations.Count);
        Assert.All(escalations,
            e => Assert.Null(e.NotificationQueuedAt));

        Assert.False(await verifyDb.NotificationOutboxMessages
            .AnyAsync(n =>
                n.ComplaintId == _complaintAId &&
                (n.EventType == "SlaResponseOverdue" ||
                 n.EventType == "SlaResolutionOverdue")));

        Assert.False(await verifyDb.InAppNotifications
            .AnyAsync(n =>
                n.ComplaintId == _complaintAId &&
                (n.EventType == "SlaResponseOverdue" ||
                 n.EventType == "SlaResolutionOverdue")));
    }

    [Fact]
    public async Task BE11_Channels_Respect_All_Preference_Combinations()
    {
        using var scope = Factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var preference = new UserNotificationPreference
        {
            OrganizationId = _organizationAId,
            UserId = _userId,
            EmailEnabled = true,
            InAppEnabled = true
        };

        db.UserNotificationPreferences.Add(preference);
        await db.SaveChangesAsync();

        var combinations = new[]
        {
            (Email: true, InApp: true),
            (Email: true, InApp: false),
            (Email: false, InApp: true),
            (Email: false, InApp: false)
        };

        foreach (var combination in combinations)
        {
            preference.EmailEnabled = combination.Email;
            preference.InAppEnabled = combination.InApp;
            preference.UpdatedAt = DateTime.UtcNow;

            await db.SaveChangesAsync();

            var key = $"be11:channels:{Guid.NewGuid():N}";

            await ComplaintManagement.Api.Services.Notifications
                .NotificationChannelRouter.QueueAsync(
                    db,
                    _organizationAId,
                    _complaintAId,
                    _userId,
                    "ComplaintStatusChanged",
                    key,
                    CancellationToken.None);

            await db.SaveChangesAsync();

            var emailCount = await db.NotificationOutboxMessages
                .CountAsync(n => n.DeduplicationKey == key);

            var inAppCount = await db.InAppNotifications
                .CountAsync(n => n.DeduplicationKey == key);

            Assert.Equal(
                combination.Email ? 1 : 0,
                emailCount);

            Assert.Equal(
                combination.InApp ? 1 : 0,
                inAppCount);
        }
    }

    [Fact]
    public async Task BE11_Channels_Disabled_Email_Is_Suppressed_At_Delivery()
    {
        string key = $"be11:delivery:{Guid.NewGuid():N}";

        using (var setupScope = Factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            await ComplaintManagement.Api.Services.Notifications
                .NotificationChannelRouter.QueueAsync(
                    db,
                    _organizationAId,
                    _complaintAId,
                    _userId,
                    "ComplaintStatusChanged",
                    key,
                    CancellationToken.None);

            await db.SaveChangesAsync();

            Assert.True(await db.NotificationOutboxMessages
                .AnyAsync(n => n.DeduplicationKey == key));

            Assert.True(await db.InAppNotifications
                .AnyAsync(n => n.DeduplicationKey == key));

            // Change the preference after notification creation
            // but before the delivery worker processes the email.
            db.UserNotificationPreferences.Add(
                new UserNotificationPreference
                {
                    OrganizationId = _organizationAId,
                    UserId = _userId,
                    EmailEnabled = false,
                    InAppEnabled = true
                });

            await db.SaveChangesAsync();
        }

        var worker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.Services.Notifications
                    .NotificationDeliveryWorker>(
                        Factory.Services);

        await worker.ProcessPendingOnceAsync();

        using var verifyScope = Factory.Services.CreateScope();

        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var email = await verifyDb.NotificationOutboxMessages
            .AsNoTracking()
            .SingleAsync(n => n.DeduplicationKey == key);

        Assert.Null(email.SentAt);
        Assert.NotNull(email.FailedAt);
        Assert.Equal(
            "EmailPreferenceDisabled",
            email.LastErrorCode);

        var inApp = await verifyDb.InAppNotifications
            .AsNoTracking()
            .SingleAsync(n => n.DeduplicationKey == key);

        Assert.Null(inApp.ReadAt);
        Assert.Equal(0, _emailService.SuccessfulSendCount);

        // Suppressed emails must not be retried.
        await worker.ProcessPendingOnceAsync();

        Assert.Equal(0, _emailService.SuccessfulSendCount);
    }

    [Fact]
    public async Task BE11_Preferences_Defaults_Update_And_Persist()
    {
        var endpoint =
            $"/api/organizations/{_organizationAId}/notifications/preferences/";

        using (var request = AuthorizedRequest(
            HttpMethod.Get, endpoint))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.True(json.RootElement
                .GetProperty("emailEnabled").GetBoolean());

            Assert.True(json.RootElement
                .GetProperty("inAppEnabled").GetBoolean());

            Assert.Equal(JsonValueKind.Null,
                json.RootElement.GetProperty("updatedAt").ValueKind);
        }

        using (var request = AuthorizedRequest(
            HttpMethod.Put, endpoint))
        {
            request.Content = JsonContent.Create(new
            {
                emailEnabled = false,
                inAppEnabled = true
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var request = AuthorizedRequest(
            HttpMethod.Put, endpoint))
        {
            request.Content = JsonContent.Create(new
            {
                emailEnabled = true,
                inAppEnabled = false
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var request = AuthorizedRequest(
            HttpMethod.Get, endpoint))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.True(json.RootElement
                .GetProperty("emailEnabled").GetBoolean());

            Assert.False(json.RootElement
                .GetProperty("inAppEnabled").GetBoolean());

            Assert.NotEqual(JsonValueKind.Null,
                json.RootElement.GetProperty("updatedAt").ValueKind);
        }

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var preference = await db.UserNotificationPreferences
            .AsNoTracking()
            .SingleAsync(p =>
                p.OrganizationId == _organizationAId &&
                p.UserId == _userId);

        Assert.True(preference.EmailEnabled);
        Assert.False(preference.InAppEnabled);

        Assert.Equal(1, await db.UserNotificationPreferences
            .CountAsync(p =>
                p.OrganizationId == _organizationAId &&
                p.UserId == _userId));
    }

    [Fact]
    public async Task BE11_Preferences_Enforce_User_And_Tenant_Isolation()
    {
        var endpoint =
            $"/api/organizations/{_organizationAId}/notifications/preferences/";

        var handler = await CreateMemberAsync(
            "ComplaintHandler", _organizationAId);

        // Any active member may configure their own preferences.
        using (var request = AuthorizedRequestAs(
            handler.UserId, HttpMethod.Put, endpoint))
        {
            request.Content = JsonContent.Create(new
            {
                emailEnabled = false,
                inAppEnabled = false
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        // The Owner must still see the default preferences.
        using (var request = AuthorizedRequest(
            HttpMethod.Get, endpoint))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.True(json.RootElement
                .GetProperty("emailEnabled").GetBoolean());

            Assert.True(json.RootElement
                .GetProperty("inAppEnabled").GetBoolean());
        }

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var preferences = await db.UserNotificationPreferences
                .AsNoTracking()
                .Where(p => p.OrganizationId == _organizationAId)
                .ToListAsync();

            var onlyPreference = Assert.Single(preferences);

            Assert.Equal(handler.UserId, onlyPreference.UserId);
            Assert.False(onlyPreference.EmailEnabled);
            Assert.False(onlyPreference.InAppEnabled);
        }

        // A member of organization A cannot access organization B.
        using (var request = AuthorizedRequestAs(
            handler.UserId,
            HttpMethod.Get,
            $"/api/organizations/{_organizationBId}/notifications/preferences/"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        // Anonymous users cannot access preferences.
        using var anonymousResponse = await Client.GetAsync(endpoint);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            anonymousResponse.StatusCode);
    }

    [Fact]
    public async Task BE12_SlaPolicy_Can_Be_Created_Updated_And_Disabled()
    {
        var endpoint =
            $"/api/organizations/{_organizationAId}/sla-policy";

        using (var getMissing = AuthorizedRequest(
            HttpMethod.Get, endpoint))
        {
            using var response = await Client.SendAsync(getMissing);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using (var create = AuthorizedRequest(
            HttpMethod.Put, endpoint))
        {
            create.Content = JsonContent.Create(new
            {
                responseTargetMinutes = 60,
                resolutionTargetMinutes = 1440,
                isActive = true
            });

            using var response = await Client.SendAsync(create);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var document = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            var root = document.RootElement;

            Assert.Equal(_organizationAId,
                root.GetProperty("organizationId").GetInt32());
            Assert.Equal(60,
                root.GetProperty("responseTargetMinutes").GetInt32());
            Assert.Equal(1440,
                root.GetProperty("resolutionTargetMinutes").GetInt32());
            Assert.True(root.GetProperty("isActive").GetBoolean());
        }

        using (var update = AuthorizedRequest(
            HttpMethod.Put, endpoint))
        {
            update.Content = JsonContent.Create(new
            {
                responseTargetMinutes = 120,
                resolutionTargetMinutes = 2880,
                isActive = false
            });

            using var response = await Client.SendAsync(update);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var getUpdated = AuthorizedRequest(
            HttpMethod.Get, endpoint))
        {
            using var response = await Client.SendAsync(getUpdated);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var document = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            var root = document.RootElement;

            Assert.Equal(120,
                root.GetProperty("responseTargetMinutes").GetInt32());
            Assert.Equal(2880,
                root.GetProperty("resolutionTargetMinutes").GetInt32());
            Assert.False(root.GetProperty("isActive").GetBoolean());
        }

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        Assert.Equal(1, await db.OrganizationSlaPolicies
            .CountAsync(p => p.OrganizationId == _organizationAId));
    }

    [Fact]
    public async Task BE12_SlaPolicy_Enforces_Tenant_Permissions_And_Validation()
    {
        var endpoint =
            $"/api/organizations/{_organizationAId}/sla-policy";

        var admin = await CreateMemberAsync(
            "OrganizationAdministrator", _organizationAId);

        var handler = await CreateMemberAsync(
            "ComplaintHandler", _organizationAId);

        using (var adminUpdate = AuthorizedRequestAs(
            admin.UserId, HttpMethod.Put, endpoint))
        {
            adminUpdate.Content = JsonContent.Create(new
            {
                responseTargetMinutes = 30,
                resolutionTargetMinutes = 240,
                isActive = true
            });

            using var response = await Client.SendAsync(adminUpdate);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var handlerGet = AuthorizedRequestAs(
            handler.UserId, HttpMethod.Get, endpoint))
        {
            using var response = await Client.SendAsync(handlerGet);
            Assert.Equal(HttpStatusCode.Forbidden,
                response.StatusCode);
        }

        using (var handlerUpdate = AuthorizedRequestAs(
            handler.UserId, HttpMethod.Put, endpoint))
        {
            handlerUpdate.Content = JsonContent.Create(new
            {
                responseTargetMinutes = 30,
                resolutionTargetMinutes = 240
            });

            using var response = await Client.SendAsync(handlerUpdate);
            Assert.Equal(HttpStatusCode.Forbidden,
                response.StatusCode);
        }

        using (var otherOrganization = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationBId}/sla-policy"))
        {
            using var response = await Client.SendAsync(otherOrganization);
            Assert.Equal(HttpStatusCode.Forbidden,
                response.StatusCode);
        }

        using (var invalid = AuthorizedRequest(
            HttpMethod.Put, endpoint))
        {
            invalid.Content = JsonContent.Create(new
            {
                responseTargetMinutes = 120,
                resolutionTargetMinutes = 60
            });

            using var response = await Client.SendAsync(invalid);
            Assert.Equal(HttpStatusCode.BadRequest,
                response.StatusCode);
        }

        using (var invalidZero = AuthorizedRequest(
            HttpMethod.Put, endpoint))
        {
            invalidZero.Content = JsonContent.Create(new
            {
                responseTargetMinutes = 0,
                resolutionTargetMinutes = 60
            });

            using var response = await Client.SendAsync(invalidZero);
            Assert.Equal(HttpStatusCode.BadRequest,
                response.StatusCode);
        }

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var policy = await db.OrganizationSlaPolicies
            .AsNoTracking()
            .SingleAsync(p => p.OrganizationId == _organizationAId);

        Assert.Equal(30, policy.ResponseTargetMinutes);
        Assert.Equal(240, policy.ResolutionTargetMinutes);
        Assert.True(policy.IsActive);
    }



    [Fact]
    public async Task BE13_Reporting_SlaPerformance_Enforces_Cohort_And_Tenant()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var now = DateTime.UtcNow;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var policyA = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId,
                ResponseTargetMinutes = 60,
                ResolutionTargetMinutes = 120,
                IsActive = true
            };

            var policyB = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationBId,
                ResponseTargetMinutes = 60,
                ResolutionTargetMinutes = 120,
                IsActive = true
            };

            db.OrganizationSlaPolicies.AddRange(policyA, policyB);
            await db.SaveChangesAsync();

            var oldComplaint = new Complaint
            {
                OrganizationId = _organizationAId,
                Subject = "BE13 out-of-range SLA complaint",
                Description = "Excluded by submitted-date cohort",
                SubmittedAt = now.AddDays(-10)
            };

            var foreignComplaint = new Complaint
            {
                OrganizationId = _organizationBId,
                Subject = "BE13 foreign-tenant SLA complaint",
                Description = "Must never appear in organization A",
                SubmittedAt = now
            };

            db.Complaints.AddRange(oldComplaint, foreignComplaint);
            await db.SaveChangesAsync();

            var started = now.AddHours(-5);

            db.ComplaintSlas.AddRange(
                new ComplaintSla
                {
                    OrganizationId = _organizationAId,
                    ComplaintId = _complaintAId,
                    PolicyId = policyA.Id,
                    CycleNumber = 1,
                    ResponseTargetMinutes = 60,
                    ResolutionTargetMinutes = 120,
                    StartedAt = started,
                    ResponseDueAt = started.AddHours(1),
                    ResolutionDueAt = started.AddHours(2),
                    FirstResponseAt = started.AddMinutes(30),
                    ResolvedAt = started.AddMinutes(90),
                    EndedAt = started.AddMinutes(90)
                },
                new ComplaintSla
                {
                    OrganizationId = _organizationAId,
                    ComplaintId = oldComplaint.Id,
                    PolicyId = policyA.Id,
                    CycleNumber = 1,
                    ResponseTargetMinutes = 60,
                    ResolutionTargetMinutes = 120,
                    StartedAt = started,
                    ResponseDueAt = started.AddHours(1),
                    ResolutionDueAt = started.AddHours(2)
                },
                new ComplaintSla
                {
                    OrganizationId = _organizationBId,
                    ComplaintId = foreignComplaint.Id,
                    PolicyId = policyB.Id,
                    CycleNumber = 1,
                    ResponseTargetMinutes = 60,
                    ResolutionTargetMinutes = 120,
                    StartedAt = started,
                    ResponseDueAt = started.AddHours(1),
                    ResolutionDueAt = started.AddHours(2)
                });

            await db.SaveChangesAsync();
        }

        var from = today.AddDays(-2).ToString("yyyy-MM-dd");
        var to = today.ToString("yyyy-MM-dd");
        var endpoint =
            $"/api/organizations/{_organizationAId}/reports/summary";

        using (var request = AuthorizedRequest(
            HttpMethod.Get,
            $"{endpoint}?from={from}&to={to}"))
        {
            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            var root = json.RootElement;
            var sla = root.GetProperty("slaPerformance");

            // Only the seeded complaint is in the authorized cohort.
            Assert.Equal(1,
                root.GetProperty("totalComplaints").GetInt32());
            Assert.Equal(1,
                sla.GetProperty("totalCycles").GetInt32());

            Assert.Equal(1,
                sla.GetProperty("response")
                    .GetProperty("met").GetInt32());
            Assert.Equal(0,
                sla.GetProperty("response")
                    .GetProperty("breached").GetInt32());

            Assert.Equal(1,
                sla.GetProperty("resolution")
                    .GetProperty("met").GetInt32());
            Assert.Equal(0,
                sla.GetProperty("resolution")
                    .GetProperty("breached").GetInt32());

            Assert.Equal(0.5,
                sla.GetProperty("averageHoursToFirstResponse")
                    .GetDouble(),
                precision: 5);
        }

        // An empty date range must produce stable, zero-valued
        // SLA metrics with no misleading average.
        using (var emptyRequest = AuthorizedRequest(
            HttpMethod.Get,
            $"{endpoint}?from=2020-01-01&to=2020-01-02"))
        {
            using var response = await Client.SendAsync(emptyRequest);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            var root = json.RootElement;
            var sla = root.GetProperty("slaPerformance");

            Assert.Equal(0,
                root.GetProperty("totalComplaints").GetInt32());
            Assert.Equal(0,
                sla.GetProperty("totalCycles").GetInt32());
            Assert.Equal(0,
                sla.GetProperty("firstResponsesRecorded").GetInt32());

            Assert.Equal(
                JsonValueKind.Null,
                sla.GetProperty("averageHoursToFirstResponse")
                    .ValueKind);

            foreach (var channel in new[] { "response", "resolution" })
            {
                var metrics = sla.GetProperty(channel);

                Assert.Equal(0, metrics.GetProperty("met").GetInt32());
                Assert.Equal(0, metrics.GetProperty("breached").GetInt32());
                Assert.Equal(0, metrics.GetProperty("pending").GetInt32());
                Assert.Equal(0,
                    metrics.GetProperty("endedBeforeDeadline")
                        .GetInt32());
            }
        }
    }

    [Fact]
    public async Task BE13_Reporting_SlaPerformance_Classifies_Cycles()
    {
        var now = DateTime.UtcNow;

        using (var setupScope = Factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var policy = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId,
                IsActive = true,
                ResponseTargetMinutes = 60,
                ResolutionTargetMinutes = 120
            };

            db.OrganizationSlaPolicies.Add(policy);
            await db.SaveChangesAsync();

            var metStart = now.AddHours(-10);
            var breachedStart = now.AddHours(-8);
            var pendingStart = now.AddMinutes(-10);
            var endedStart = now.AddHours(-4);

            db.ComplaintSlas.AddRange(
                new ComplaintSla
                {
                    OrganizationId = _organizationAId,
                    ComplaintId = _complaintAId,
                    PolicyId = policy.Id,
                    CycleNumber = 1,
                    ResponseTargetMinutes = 60,
                    ResolutionTargetMinutes = 120,
                    StartedAt = metStart,
                    ResponseDueAt = metStart.AddHours(1),
                    ResolutionDueAt = metStart.AddHours(2),
                    FirstResponseAt = metStart.AddMinutes(30),
                    ResolvedAt = metStart.AddMinutes(90),
                    EndedAt = metStart.AddMinutes(90)
                },
                new ComplaintSla
                {
                    OrganizationId = _organizationAId,
                    ComplaintId = _complaintAId,
                    PolicyId = policy.Id,
                    CycleNumber = 2,
                    ResponseTargetMinutes = 60,
                    ResolutionTargetMinutes = 120,
                    StartedAt = breachedStart,
                    ResponseDueAt = breachedStart.AddHours(1),
                    ResolutionDueAt = breachedStart.AddHours(2),
                    FirstResponseAt = breachedStart.AddHours(3),
                    ResolvedAt = breachedStart.AddHours(4),
                    EndedAt = breachedStart.AddHours(4)
                },
                new ComplaintSla
                {
                    OrganizationId = _organizationAId,
                    ComplaintId = _complaintAId,
                    PolicyId = policy.Id,
                    CycleNumber = 3,
                    ResponseTargetMinutes = 60,
                    ResolutionTargetMinutes = 120,
                    StartedAt = endedStart,
                    ResponseDueAt = endedStart.AddHours(1),
                    ResolutionDueAt = endedStart.AddHours(2),
                    EndedAt = endedStart.AddMinutes(20)
                },
                new ComplaintSla
                {
                    OrganizationId = _organizationAId,
                    ComplaintId = _complaintAId,
                    PolicyId = policy.Id,
                    CycleNumber = 4,
                    ResponseTargetMinutes = 60,
                    ResolutionTargetMinutes = 120,
                    StartedAt = pendingStart,
                    ResponseDueAt = pendingStart.AddHours(1),
                    ResolutionDueAt = pendingStart.AddHours(2)
                });

            await db.SaveChangesAsync();
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var from = today.AddDays(-2).ToString("yyyy-MM-dd");
        var to = today.ToString("yyyy-MM-dd");

        using var request = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/reports/summary" +
            $"?from={from}&to={to}");

        using var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var root = json.RootElement;
        var sla = root.GetProperty("slaPerformance");

        // Four SLA cycles belong to one submitted complaint.
        Assert.Equal(1, root.GetProperty("totalComplaints").GetInt32());
        Assert.Equal(4, sla.GetProperty("totalCycles").GetInt32());

        Assert.Equal(
            2,
            sla.GetProperty("firstResponsesRecorded").GetInt32());

        Assert.Equal(
            1.75,
            sla.GetProperty("averageHoursToFirstResponse").GetDouble(),
            precision: 5);

        var responseMetrics = sla.GetProperty("response");
        Assert.Equal(1, responseMetrics.GetProperty("met").GetInt32());
        Assert.Equal(1, responseMetrics.GetProperty("breached").GetInt32());
        Assert.Equal(1, responseMetrics.GetProperty("pending").GetInt32());
        Assert.Equal(
            1,
            responseMetrics.GetProperty("endedBeforeDeadline").GetInt32());

        var resolutionMetrics = sla.GetProperty("resolution");
        Assert.Equal(1, resolutionMetrics.GetProperty("met").GetInt32());
        Assert.Equal(1, resolutionMetrics.GetProperty("breached").GetInt32());
        Assert.Equal(1, resolutionMetrics.GetProperty("pending").GetInt32());
        Assert.Equal(
            1,
            resolutionMetrics.GetProperty("endedBeforeDeadline").GetInt32());
    }

    [Fact]
    public async Task BE12_Reporting_Summary_Aggregates_Tenant_Complaints()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        int categoryId;
        int departmentId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var category = new ComplaintCategory
            {
                OrganizationId = _organizationAId,
                Name = "Academic",
                Code = "BE12_ACADEMIC"
            };

            var department = new OrganizationDepartment
            {
                OrganizationId = _organizationAId,
                Name = "Student Services",
                Code = "BE12_STUDENT"
            };

            db.ComplaintCategories.Add(category);
            db.OrganizationDepartments.Add(department);
            await db.SaveChangesAsync();

            categoryId = category.Id;
            departmentId = department.Id;

            DateTime AtUtc(int daysAgo) => DateTime.SpecifyKind(
                today.AddDays(-daysAgo).ToDateTime(
                    TimeOnly.MinValue).AddHours(12),
                DateTimeKind.Utc);

            db.Complaints.AddRange(
                new Complaint
                {
                    OrganizationId = _organizationAId,
                    SubmittedByUserId = _userId,
                    Subject = "BE12 assigned complaint",
                    Description = "Reporting aggregation fixture",
                    Status = "In Progress",
                    Priority = "High",
                    CategoryId = categoryId,
                    DepartmentId = departmentId,
                    AssignedToUserId = _userId,
                    SubmittedAt = AtUtc(2)
                },
                new Complaint
                {
                    OrganizationId = _organizationAId,
                    SubmittedByUserId = _userId,
                    Subject = "BE12 closed complaint",
                    Description = "Reporting aggregation fixture",
                    Status = "Closed",
                    Priority = "Normal",
                    CategoryId = categoryId,
                    DepartmentId = departmentId,
                    SubmittedAt = AtUtc(1),
                    ResolvedAt = AtUtc(1).AddHours(1),
                    ClosedAt = AtUtc(1).AddHours(2)
                },
                new Complaint
                {
                    OrganizationId = _organizationAId,
                    Subject = "BE12 out-of-range complaint",
                    Description = "Must not be counted",
                    Status = "Submitted",
                    SubmittedAt = AtUtc(10)
                },
                new Complaint
                {
                    OrganizationId = _organizationBId,
                    Subject = "BE12 another tenant",
                    Description = "Must not be counted",
                    Status = "Closed",
                    SubmittedAt = AtUtc(1)
                });

            await db.SaveChangesAsync();
        }

        var from = today.AddDays(-3).ToString("yyyy-MM-dd");
        var to = today.ToString("yyyy-MM-dd");

        using var request = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/reports/summary" +
            $"?from={from}&to={to}");

        using var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var root = json.RootElement;

        // Includes the original seeded complaint and the two new
        // in-range complaints, but not the old or foreign-tenant rows.
        Assert.Equal(3,
            root.GetProperty("totalComplaints").GetInt32());
        Assert.Equal(1,
            root.GetProperty("assignedComplaints").GetInt32());
        Assert.Equal(2,
            root.GetProperty("unassignedComplaints").GetInt32());
        Assert.Equal(1,
            root.GetProperty("currentlyClosedComplaints").GetInt32());
        Assert.Equal(1,
            root.GetProperty("everResolvedComplaints").GetInt32());

        var statuses = root.GetProperty("byStatus")
            .EnumerateArray().ToList();

        Assert.Contains(statuses, item =>
            item.GetProperty("status").GetString() == "Submitted" &&
            item.GetProperty("count").GetInt32() == 1);

        Assert.Contains(statuses, item =>
            item.GetProperty("status").GetString() == "In Progress" &&
            item.GetProperty("count").GetInt32() == 1);

        Assert.Contains(statuses, item =>
            item.GetProperty("status").GetString() == "Closed" &&
            item.GetProperty("count").GetInt32() == 1);

        var categories = root.GetProperty("byCategory")
            .EnumerateArray().ToList();

        Assert.Contains(categories, item =>
            item.GetProperty("categoryId").GetInt32() == categoryId &&
            item.GetProperty("count").GetInt32() == 2);

        var departments = root.GetProperty("byDepartment")
            .EnumerateArray().ToList();

        Assert.Contains(departments, item =>
            item.GetProperty("departmentId").GetInt32() == departmentId &&
            item.GetProperty("count").GetInt32() == 2);

        var priorities = root.GetProperty("byPriority")
            .EnumerateArray().ToList();

        Assert.Contains(priorities, item =>
            item.GetProperty("priority").GetString() == "High" &&
            item.GetProperty("count").GetInt32() == 1);
    }


    [Fact]
    public async Task BE12_Advanced_Analytics_Handles_Reopening_And_First_Resolution()
    {
        var submittedAt = DateTime.UtcNow.Date
            .AddDays(-1).AddHours(8);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var workflow = new WorkflowDefinition
            {
                OrganizationId = _organizationAId,
                Name = "BE12 analytics workflow",
                IsActive = true
            };
            db.WorkflowDefinitions.Add(workflow);
            await db.SaveChangesAsync();

            var active = new WorkflowState
            {
                WorkflowDefinitionId = workflow.Id,
                Name = "In Progress",
                Code = "BE12_ACTIVE",
                IsInitial = true,
                LifecycleStage = "Active"
            };
            var resolved = new WorkflowState
            {
                WorkflowDefinitionId = workflow.Id,
                Name = "Resolved",
                Code = "BE12_RESOLVED",
                LifecycleStage = "Resolved"
            };
            db.WorkflowStates.AddRange(active, resolved);
            await db.SaveChangesAsync();

            var complaint = await db.Complaints
                .SingleAsync(c => c.Id == _complaintAId);

            complaint.SubmittedAt = submittedAt;
            complaint.WorkflowStateId = active.Id;
            complaint.Status = active.Name;
            complaint.AssignedToUserId = _userId;
            complaint.ResolvedAt = null;
            complaint.ClosedAt = null;
            complaint.LastReopenedAt = submittedAt.AddHours(3);

            // This older-style row has a current resolution timestamp,
            // but no corresponding lifecycle-history event.
            db.Complaints.Add(new Complaint
            {
                OrganizationId = _organizationAId,
                Subject = "BE12 legacy resolution",
                Description = "Resolution timestamp without history",
                SubmittedAt = submittedAt.AddMinutes(30),
                Status = "Resolved",
                ResolvedAt = submittedAt.AddHours(4)
            });

            db.ComplaintLifecycleHistory.AddRange(
                new ComplaintLifecycleHistory
                {
                    OrganizationId = _organizationAId,
                    ComplaintId = _complaintAId,
                    FromWorkflowStateId = active.Id,
                    ToWorkflowStateId = resolved.Id,
                    ActorUserId = _userId,
                    EventType = "Resolved",
                    OccurredAt = submittedAt.AddHours(2)
                },
                new ComplaintLifecycleHistory
                {
                    OrganizationId = _organizationAId,
                    ComplaintId = _complaintAId,
                    FromWorkflowStateId = resolved.Id,
                    ToWorkflowStateId = active.Id,
                    ActorUserId = _userId,
                    EventType = "Reopened",
                    OccurredAt = submittedAt.AddHours(3)
                });

            await db.SaveChangesAsync();
        }

        var day = DateOnly.FromDateTime(submittedAt);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        using var request = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/reports/summary" +
            $"?from={day:yyyy-MM-dd}&to={today:yyyy-MM-dd}");

        using var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var root = document.RootElement;

        Assert.Equal(2,
            root.GetProperty("totalComplaints").GetInt32());

        // The reopened complaint is historically resolved,
        // but is NOT currently resolved.
        Assert.Equal(2,
            root.GetProperty("everResolvedComplaints").GetInt32());
        Assert.Equal(1,
            root.GetProperty("currentlyResolvedComplaints").GetInt32());
        Assert.Equal(1,
            root.GetProperty("reopenedComplaints").GetInt32());

        var performance =
            root.GetProperty("resolutionPerformance");

        Assert.Equal(1, performance
            .GetProperty("complaintsWithFirstResolution").GetInt32());

        Assert.Equal(1, performance
            .GetProperty("resolvedTransitionCount").GetInt32());

        Assert.Equal(1, performance
            .GetProperty("reopenedTransitionCount").GetInt32());

        Assert.InRange(
            performance
                .GetProperty("averageHoursToFirstResolution")
                .GetDouble(),
            1.999,
            2.001);

        var daily = root.GetProperty("dailySubmissionTrend")
            .EnumerateArray().ToList();

        Assert.Equal(2, daily.Count);
        Assert.Equal(2,
            daily[0].GetProperty("count").GetInt32());
        Assert.Equal(0,
            daily[1].GetProperty("count").GetInt32());

        var workload = root.GetProperty("handlerWorkload")
            .EnumerateArray().ToList();

        Assert.Single(workload);
        Assert.Equal(_userId, workload[0]
            .GetProperty("handlerUserId").GetInt32());
        Assert.Equal(1, workload[0]
            .GetProperty("assignedComplaints").GetInt32());
    }

    [Fact]
    public async Task BE12_Reporting_Enforces_Authorization_And_Date_Bounds()
    {
        var endpoint =
            $"/api/organizations/{_organizationAId}/reports/summary";

        var handler = await CreateMemberAsync(
            "ComplaintHandler", _organizationAId);

        using (var denied = AuthorizedRequestAs(
            handler.UserId, HttpMethod.Get, endpoint))
        {
            using var response = await Client.SendAsync(denied);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        using (var crossTenant = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationBId}/reports/summary"))
        {
            using var response = await Client.SendAsync(crossTenant);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        using (var anonymous = await Client.GetAsync(endpoint))
        {
            Assert.Equal(HttpStatusCode.Unauthorized,
                anonymous.StatusCode);
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var start = today.ToString("yyyy-MM-dd");
        var before = today.AddDays(-1).ToString("yyyy-MM-dd");

        using (var invalid = AuthorizedRequest(
            HttpMethod.Get,
            $"{endpoint}?from={start}&to={before}"))
        {
            using var response = await Client.SendAsync(invalid);
            Assert.Equal(HttpStatusCode.BadRequest,
                response.StatusCode);
        }

        using (var oversized = AuthorizedRequest(
            HttpMethod.Get,
            $"{endpoint}?from=2020-01-01&to=2026-01-01"))
        {
            using var response = await Client.SendAsync(oversized);
            Assert.Equal(HttpStatusCode.BadRequest,
                response.StatusCode);
        }

        using (var empty = AuthorizedRequest(
            HttpMethod.Get,
            $"{endpoint}?from=2020-01-01&to=2020-01-02"))
        {
            using var response = await Client.SendAsync(empty);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.Equal(0, json.RootElement
                .GetProperty("totalComplaints").GetInt32());

            Assert.Empty(json.RootElement
                .GetProperty("byStatus").EnumerateArray());
        }
    }

    [Fact]
    public async Task BE11_Submission_Queues_Only_Eligible_Tenant_Administrators()
    {
        var administrator = await CreateMemberAsync(
            "OrganizationAdministrator", _organizationAId);

        var otherTenantAdministrator = await CreateMemberAsync(
            "OrganizationAdministrator", _organizationBId);

        using var request = AuthorizedRequest(
            HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/complaints");

        request.Content = JsonContent.Create(new
        {
            subject = "BE-11 notification submission",
            description = "Testing transactional notification creation."
        });

        using var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var complaintId = json.RootElement.GetProperty("id").GetInt32();

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

        var notifications = await db.NotificationOutboxMessages
            .AsNoTracking()
            .Where(n => n.ComplaintId == complaintId)
            .ToListAsync();

        var notification = Assert.Single(notifications);

        Assert.Equal(_organizationAId, notification.OrganizationId);
        Assert.Equal(administrator.UserId, notification.RecipientUserId);
        Assert.Equal("ComplaintSubmitted", notification.EventType);

        Assert.NotEqual(_userId, notification.RecipientUserId);
        Assert.NotEqual(
            otherTenantAdministrator.UserId,
            notification.RecipientUserId);

        Assert.Equal(0, notification.AttemptCount);
        Assert.Null(notification.SentAt);
        Assert.Null(notification.FailedAt);
        Assert.Null(notification.LeaseToken);

        Assert.Equal(
            $"complaint:{complaintId}:submitted:user:{administrator.UserId}",
            notification.DeduplicationKey);

        // Default preferences must create a matching in-app entry.
        var inApp = Assert.Single(
            await db.InAppNotifications.AsNoTracking()
                .Where(n => n.ComplaintId == complaintId)
                .ToListAsync());

        Assert.Equal(_organizationAId, inApp.OrganizationId);
        Assert.Equal(administrator.UserId, inApp.RecipientUserId);
        Assert.Equal("ComplaintSubmitted", inApp.EventType);
        Assert.Equal(notification.DeduplicationKey, inApp.DeduplicationKey);
        Assert.Null(inApp.ReadAt);

        // No inbox entry for the submitter or a different tenant.
        Assert.NotEqual(_userId, inApp.RecipientUserId);
        Assert.NotEqual(otherTenantAdministrator.UserId, inApp.RecipientUserId);
    }

    [Fact]
    public async Task BE11_Assignment_Queues_One_Notification_For_Handler()
    {
        var handler = await CreateMemberAsync(
            "ComplaintHandler", _organizationAId);

        var endpoint =
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/assignment";

        using (var request = AuthorizedRequest(HttpMethod.Patch, endpoint))
        {
            request.Content = JsonContent.Create(new
            {
                assignedToUserId = handler.UserId,
                reason = "BE-11 assignment notification test"
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var repeat = AuthorizedRequest(HttpMethod.Patch, endpoint))
        {
            repeat.Content = JsonContent.Create(new
            {
                assignedToUserId = handler.UserId,
                reason = "Repeated assignment"
            });

            using var response = await Client.SendAsync(repeat);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        }

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

        var notification = Assert.Single(
            await db.NotificationOutboxMessages.AsNoTracking()
                .Where(n =>
                    n.OrganizationId == _organizationAId &&
                    n.ComplaintId == _complaintAId)
                .ToListAsync());

        Assert.Equal(handler.UserId, notification.RecipientUserId);
        Assert.Equal("ComplaintAssigned", notification.EventType);
        Assert.Equal(0, notification.AttemptCount);
        Assert.Null(notification.SentAt);

        var history = await db.ComplaintAssignmentHistory
            .AsNoTracking()
            .SingleAsync(h =>
                h.OrganizationId == _organizationAId &&
                h.ComplaintId == _complaintAId);

        Assert.Equal(
            $"assignment:{history.Id}:user:{handler.UserId}",
            notification.DeduplicationKey);

        // Repeated assignment attempts must not duplicate either channel.
        var inApp = Assert.Single(
            await db.InAppNotifications.AsNoTracking()
                .Where(n =>
                    n.OrganizationId == _organizationAId &&
                    n.ComplaintId == _complaintAId)
                .ToListAsync());

        Assert.Equal(handler.UserId, inApp.RecipientUserId);
        Assert.Equal("ComplaintAssigned", inApp.EventType);
        Assert.Equal(notification.DeduplicationKey, inApp.DeduplicationKey);
        Assert.Null(inApp.ReadAt);
    }

    [Fact]
    public async Task BE10_Reclassification_Records_Previous_And_New_Values()
    {
        int categoryId;
        int departmentId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var category = new ComplaintCategory
            {
                OrganizationId = _organizationAId,
                Name = "Academic",
                Code = "ACADEMIC"
            };

            var department = new OrganizationDepartment
            {
                OrganizationId = _organizationAId,
                Name = "Student Affairs",
                Code = "STUDENT_AFFAIRS"
            };

            db.ComplaintCategories.Add(category);
            db.OrganizationDepartments.Add(department);
            await db.SaveChangesAsync();

            categoryId = category.Id;
            departmentId = department.Id;
        }

        var url =
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/classification";

        using var request = AuthorizedRequest(HttpMethod.Put, url);
        request.Content = JsonContent.Create(new
        {
            categoryId,
            departmentId,
            expectedCategoryId = (int?)null,
            expectedDepartmentId = (int?)null
        });

        using var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using (var staleRequest = AuthorizedRequest(HttpMethod.Put, url))
        {
            staleRequest.Content = JsonContent.Create(new
            {
                categoryId = (int?)null,
                departmentId = (int?)null,
                expectedCategoryId = (int?)null,
                expectedDepartmentId = (int?)null
            });

            using var staleResponse = await Client.SendAsync(staleRequest);
            Assert.Equal(HttpStatusCode.Conflict, staleResponse.StatusCode);
        }

        using var scope2 = Factory.Services.CreateScope();
        var verifyDb = scope2.ServiceProvider.GetRequiredService<ComplaintDbContext>();

        var complaint = await verifyDb.Complaints.AsNoTracking()
            .SingleAsync(c => c.Id == _complaintAId);

        Assert.Equal(categoryId, complaint.CategoryId);
        Assert.Equal(departmentId, complaint.DepartmentId);

        var history = await verifyDb.ComplaintClassificationHistory
            .AsNoTracking()
            .SingleAsync(h =>
                h.OrganizationId == _organizationAId &&
                h.ComplaintId == _complaintAId);

        Assert.Null(history.PreviousCategoryId);
        Assert.Null(history.PreviousDepartmentId);
        Assert.Equal(categoryId, history.NewCategoryId);
        Assert.Equal(departmentId, history.NewDepartmentId);
        Assert.Equal(_userId, history.ChangedByUserId);

        Assert.True(await verifyDb.OrganizationAuditEvents.AnyAsync(e =>
            e.OrganizationId == _organizationAId &&
            e.EventType == "ComplaintClassificationChanged"));

        using var activity = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/activity");

        using var activityResponse = await Client.SendAsync(activity);
        Assert.Equal(HttpStatusCode.OK, activityResponse.StatusCode);

        var activityBody = await activityResponse.Content.ReadAsStringAsync();
        Assert.Contains("ClassificationChanged", activityBody);
    }

    [Fact]
    public async Task BE10_Reclassification_Rejects_Unauthorized_And_Invalid_Selections()
    {
        int foreignCategoryId;
        int inactiveCategoryId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var foreign = new ComplaintCategory
            {
                OrganizationId = _organizationBId,
                Name = "Foreign",
                Code = "FOREIGN"
            };

            var inactive = new ComplaintCategory
            {
                OrganizationId = _organizationAId,
                Name = "Inactive",
                Code = "INACTIVE",
                IsActive = false
            };

            db.ComplaintCategories.AddRange(foreign, inactive);
            await db.SaveChangesAsync();

            foreignCategoryId = foreign.Id;
            inactiveCategoryId = inactive.Id;
        }

        var url =
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/classification";

        var handler = await CreateMemberAsync(
            "ComplaintHandler", _organizationAId);

        using (var denied = AuthorizedRequestAs(
            handler.UserId, HttpMethod.Put, url))
        {
            denied.Content = JsonContent.Create(new
            {
                categoryId = (int?)null,
                departmentId = (int?)null,
                expectedCategoryId = (int?)null,
                expectedDepartmentId = (int?)null
            });

            using var response = await Client.SendAsync(denied);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        foreach (var invalidId in new[] { foreignCategoryId, inactiveCategoryId })
        {
            using var request = AuthorizedRequest(HttpMethod.Put, url);
            request.Content = JsonContent.Create(new
            {
                categoryId = invalidId,
                departmentId = (int?)null,
                expectedCategoryId = (int?)null,
                expectedDepartmentId = (int?)null
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var scope2 = Factory.Services.CreateScope();
        var verifyDb = scope2.ServiceProvider.GetRequiredService<ComplaintDbContext>();

        Assert.False(await verifyDb.ComplaintClassificationHistory.AnyAsync(
            h => h.ComplaintId == _complaintAId &&
                 h.OrganizationId == _organizationAId));
    }

    [Fact]
    public async Task BE10_Database_Rejects_Cross_Tenant_Configuration()
    {
        int otherCategoryId;
        int otherDepartmentId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var category = new ComplaintCategory
            {
                OrganizationId = _organizationBId,
                Name = "Foreign Category",
                Code = "FOREIGN_CATEGORY"
            };

            var department = new OrganizationDepartment
            {
                OrganizationId = _organizationBId,
                Name = "Foreign Department",
                Code = "FOREIGN_DEPARTMENT"
            };

            db.ComplaintCategories.Add(category);
            db.OrganizationDepartments.Add(department);
            await db.SaveChangesAsync();

            otherCategoryId = category.Id;
            otherDepartmentId = department.Id;
        }

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            db.Complaints.Add(new Complaint
            {
                OrganizationId = _organizationAId,
                CategoryId = otherCategoryId,
                Subject = "Invalid category relationship",
                Description = "Must fail at database level"
            });

            await Assert.ThrowsAsync<DbUpdateException>(
                () => db.SaveChangesAsync());
        }

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            db.Complaints.Add(new Complaint
            {
                OrganizationId = _organizationAId,
                DepartmentId = otherDepartmentId,
                Subject = "Invalid department relationship",
                Description = "Must fail at database level"
            });

            await Assert.ThrowsAsync<DbUpdateException>(
                () => db.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Owner_Can_Read_And_Update_Complaint_Submission_Settings()
    {
        using (var get = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            var response = await Client.SendAsync(get);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.True(document.RootElement.GetProperty("allowRegisteredSubmissions").GetBoolean());
            Assert.False(document.RootElement.GetProperty("allowGuestSubmissions").GetBoolean());
        }

        using (var update = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            update.Content = JsonContent.Create(new { allowRegisteredSubmissions = true, allowGuestSubmissions = true });
            var response = await Client.SendAsync(update);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var organization = await db.Organizations.SingleAsync(o => o.Id == _organizationAId);
        Assert.True(organization.AllowGuestSubmissions);
        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a =>
            a.OrganizationId == _organizationAId && a.ActorUserId == _userId &&
            a.EventType == "ComplaintSubmissionSettingsUpdated"));
    }

    [Fact]
    public async Task NonMember_Cannot_Change_Complaint_Submission_Settings()
    {
        using var request = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationBId}/complaint-submission-settings");
        request.Content = JsonContent.Create(new { allowRegisteredSubmissions = false, allowGuestSubmissions = true });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Account_Context_Uses_Active_Memberships_And_Revocation_Invalidates_Issued_Tokens()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            db.OrganizationMemberships.Add(new OrganizationMembership
            {
                OrganizationId = _organizationBId, UserId = _userId, Role = "ComplaintHandler"
            });
            await db.SaveChangesAsync();
        }

        using var context = AuthorizedRequest(HttpMethod.Get, "/api/me");
        using var response = await Client.SendAsync(context);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var memberships = document.RootElement.GetProperty("memberships").EnumerateArray().ToArray();
        Assert.Equal(2, memberships.Length);
        Assert.Contains("ManageOrganization", memberships[0].GetProperty("permissions").GetRawText());
        Assert.Contains("ViewAssignedComplaints", memberships[1].GetProperty("permissions").GetRawText());
        Assert.DoesNotContain("ManageOrganization", memberships[1].GetProperty("permissions").GetRawText());

        using var revoke = AuthorizedRequest(HttpMethod.Post, "/api/me/sessions/revoke");
        using var oldSession = AuthorizedRequest(HttpMethod.Get, "/api/me");
        Assert.Equal(HttpStatusCode.NoContent, (await Client.SendAsync(revoke)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client.SendAsync(oldSession)).StatusCode);
    }

    [Fact]
    public async Task Anonymous_Intake_Enforces_Policy_And_Credential_And_Provides_A_Public_Mailbox()
    {
        var portal = $"/api/public/organizations/{_organizationASlug}";
        var submission = new { submissionMode = "anonymous", subject = "Anonymous issue", description = "Please investigate." };
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Client.PostAsJsonAsync(portal + "/complaints", submission)).StatusCode);

        await SetPolicy(true);
        using var options = await Client.GetFromJsonAsync<JsonDocument>(portal + "/submission-options");
        Assert.True(options!.RootElement.GetProperty("allowAnonymousSubmissions").GetBoolean());
        Assert.False(options.RootElement.GetProperty("allowGuestSubmissions").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Client.PostAsJsonAsync(portal + "/complaints", new
            {
                submission.submissionMode, submission.subject, submission.description, guestEmail = "person@example.invalid"
            })).StatusCode);

        // A supplied platform bearer does not link the account to an anonymous submission.
        using var submitRequest = AuthorizedRequest(HttpMethod.Post, portal + "/complaints");
        submitRequest.Content = JsonContent.Create(submission);
        using var submitted = await Client.SendAsync(submitRequest);
        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        using var receipt = JsonDocument.Parse(await submitted.Content.ReadAsStringAsync());
        var reference = receipt.RootElement.GetProperty("reference").GetString();
        var token = receipt.RootElement.GetProperty("guestAccessToken").GetString();
        int complaintId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var complaint = await db.Complaints.SingleAsync(c => c.PublicReference == reference);
            complaintId = complaint.Id;
            Assert.True(complaint.IsAnonymous);
            Assert.Null(complaint.SubmittedByUserId);
            Assert.Null(complaint.GuestName);
            Assert.Null(complaint.GuestEmail);
            var credential = await db.ComplaintGuestAccesses.SingleAsync(a => a.ComplaintId == complaint.Id);
            Assert.NotEqual(token, credential.TokenHash);
        }

        var publicPath = $"/api/public/complaints/{reference}";
        var staffPath = $"/api/organizations/{_organizationAId}/complaints/{complaintId}/messages";
        foreach (var type in new[] { "PublicReply", "InternalNote" })
        {
            using var reply = AuthorizedRequest(HttpMethod.Post, staffPath);
            reply.Content = JsonContent.Create(new { messageType = type, body = type + " contents" });
            Assert.Equal(HttpStatusCode.Created, (await Client.SendAsync(reply)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync(publicPath + "/timeline")).StatusCode);
        using var wrongReference = CredentialRequest(HttpMethod.Get, "/api/public/complaints/CMP-WRONG/timeline");
        Assert.Equal(HttpStatusCode.NotFound, (await Client.SendAsync(wrongReference)).StatusCode);

        await SetPolicy(false);
        using var followUp = CredentialRequest(HttpMethod.Post, publicPath + "/messages");
        followUp.Content = JsonContent.Create(new { messageType = "ComplainantResponse", body = "Anonymous follow-up." });
        Assert.Equal(HttpStatusCode.Created, (await Client.SendAsync(followUp)).StatusCode);

        using var timeline = CredentialRequest(HttpMethod.Get, publicPath + "/timeline");
        using var tracked = await Client.SendAsync(timeline);
        Assert.Equal(HttpStatusCode.OK, tracked.StatusCode);
        var body = await tracked.Content.ReadAsStringAsync();
        Assert.Contains("PublicReply contents", body);
        Assert.Contains("Anonymous follow-up.", body);
        Assert.DoesNotContain("InternalNote contents", body);
        using var revoke = CredentialRequest(HttpMethod.Post, publicPath + "/guest/revoke");
        Assert.Equal(HttpStatusCode.NoContent, (await Client.SendAsync(revoke)).StatusCode);
        using var afterRevoke = CredentialRequest(HttpMethod.Get, publicPath + "/timeline");
        Assert.Equal(HttpStatusCode.NotFound, (await Client.SendAsync(afterRevoke)).StatusCode);

        using var auditScope = Factory.Services.CreateScope();
        var auditDb = auditScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var events = await auditDb.OrganizationAuditEvents.Where(a => a.TargetComplaintId == complaintId).ToListAsync();
        Assert.Contains(events, e => e.EventType == "AnonymousComplaintAccessCreated");
        Assert.Contains(events, e => e.EventType == "AnonymousComplaintAccessed");
        Assert.Contains(events, e => e.EventType == "AnonymousComplaintResponseCreated");
        Assert.Contains(events, e => e.EventType == "AnonymousComplaintAccessRevoked");
        Assert.All(events, e => { Assert.Null(e.ActorUserId); Assert.Null(e.TargetEmail); });

        async Task SetPolicy(bool enabled)
        {
            using var settings = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings");
            settings.Content = JsonContent.Create(new
            {
                allowRegisteredSubmissions = false, allowGuestSubmissions = false,
                allowAnonymousSubmissions = enabled, anonymousRetentionDays = 90
            });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(settings)).StatusCode);
        }

        HttpRequestMessage CredentialRequest(HttpMethod method, string path)
        {
            var request = new HttpRequestMessage(method, path);
            request.Headers.Add("X-Guest-Access-Token", token);
            return request;
        }
    }

    [Fact]
    public async Task Anonymous_Complainant_File_Names_Are_Replaced_And_Staff_File_Names_Are_Kept()
    {
        var portal = $"/api/public/organizations/{_organizationASlug}";
        using (var settings = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            settings.Content = JsonContent.Create(new
            {
                allowRegisteredSubmissions = false, allowGuestSubmissions = false,
                allowAnonymousSubmissions = true, anonymousRetentionDays = 90
            });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(settings)).StatusCode);
        }
        using var submitted = await Client.PostAsJsonAsync(portal + "/complaints",
            new { submissionMode = "anonymous", subject = "Anonymous files", description = "With evidence." });
        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        using var receipt = JsonDocument.Parse(await submitted.Content.ReadAsStringAsync());
        var reference = receipt.RootElement.GetProperty("reference").GetString();
        var token = receipt.RootElement.GetProperty("guestAccessToken").GetString();
        int complaintId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            complaintId = (await db.Complaints.SingleAsync(c => c.PublicReference == reference)).Id;
        }

        async Task<JsonDocument> Upload(HttpRequestMessage request, byte[] content, string name)
        {
            using var multipart = new MultipartFormDataContent();
            multipart.Add(new ByteArrayContent(content), "file", name);
            request.Content = multipart;
            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        }

        HttpRequestMessage GuestUpload()
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"/api/public/complaints/{reference}/attachments");
            request.Headers.Add("X-Guest-Access-Token", token);
            return request;
        }

        using var first = await Upload(GuestUpload(),
            TestImages.Picture(SkiaSharp.SKEncodedImageFormat.Png), "John Banda passport.PNG");
        using var second = await Upload(GuestUpload(),
            TestImages.Picture(SkiaSharp.SKEncodedImageFormat.Jpeg), "Holiday in Ndola.jpeg");
        Assert.Equal("attachment-1.png", first.RootElement.GetProperty("originalFileName").GetString());
        Assert.Equal("attachment-2.jpeg", second.RootElement.GetProperty("originalFileName").GetString());

        using var staff = await Upload(
            AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationAId}/complaints/{complaintId}/attachments"),
            Encoding.UTF8.GetBytes("Interview notes"), "staff-notes.txt");
        Assert.Equal("staff-notes.txt", staff.RootElement.GetProperty("originalFileName").GetString());

        using var storedScope = Factory.Services.CreateScope();
        var storedDb = storedScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var names = await storedDb.ComplaintAttachments.Where(a => a.ComplaintId == complaintId)
            .OrderBy(a => a.Id).Select(a => a.OriginalFileName).ToListAsync();
        Assert.Equal(["attachment-1.png", "attachment-2.jpeg", "staff-notes.txt"], names);

        var id = first.RootElement.GetProperty("id").GetInt64();
        using var download = GuestUpload();
        download.Method = HttpMethod.Get;
        download.RequestUri = new Uri($"/api/public/complaints/{reference}/attachments/{id}", UriKind.Relative);
        using var downloaded = await Client.SendAsync(download);
        Assert.Equal(HttpStatusCode.OK, downloaded.StatusCode);
        var disposition = downloaded.Content.Headers.ContentDisposition!.ToString();
        Assert.Contains("attachment-1.png", disposition);
        Assert.DoesNotContain("Banda", disposition);
        Assert.DoesNotContain("passport", disposition);
    }

    [Fact]
    public async Task Anonymous_Retention_Purges_Expired_Content_And_Preserves_Other_Complaints()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var organization = await db.Organizations.SingleAsync(o => o.Id == _organizationAId);
        organization.AnonymousRetentionDays = 7;
        var expired = new Complaint
        {
            OrganizationId = _organizationAId, Subject = "Expired report", Description = "Sensitive narrative",
            IsAnonymous = true, SubmittedAt = DateTime.UtcNow.AddDays(-8)
        };
        var active = new Complaint
        {
            OrganizationId = _organizationAId, Subject = "Recent report", Description = "Still within retention",
            IsAnonymous = true, SubmittedAt = DateTime.UtcNow.AddDays(-2)
        };
        db.Complaints.AddRange(expired, active);
        await db.SaveChangesAsync();
        db.ComplaintMessages.Add(new ComplaintMessage
        {
            ComplaintId = expired.Id, OrganizationId = _organizationAId, Body = "Sensitive follow-up",
            MessageType = "ComplainantResponse"
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        Assert.Equal(1, await AnonymousComplaintRetentionWorker.PurgeBatchAsync(db, CancellationToken.None));
        Assert.Equal(0, await AnonymousComplaintRetentionWorker.PurgeBatchAsync(db, CancellationToken.None));
        var redacted = await db.Complaints.SingleAsync(c => c.Id == expired.Id);
        Assert.NotNull(redacted.AnonymousContentPurgedAt);
        Assert.Empty(redacted.Description);
        Assert.Empty(await db.ComplaintMessages.Where(m => m.ComplaintId == expired.Id).ToListAsync());
        Assert.Equal(active.Description, (await db.Complaints.SingleAsync(c => c.Id == active.Id)).Description);
    }

    [Fact]
    public async Task Staff_Complainant_Cannot_Reach_Their_Own_Complaint_Through_Staff_Routes()
    {
        var reference = await GetComplaintReferenceAsync();
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var complaint = await db.Complaints.SingleAsync(c => c.Id == _complaintAId);
            complaint.SubmittedByUserId = _userId;
            await db.SaveChangesAsync();
        }

        using var staff = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/messages");
        Assert.Equal(HttpStatusCode.Forbidden, (await Client.SendAsync(staff)).StatusCode);
        using var mine = AuthorizedRequest(HttpMethod.Get, $"/api/public/complaints/{reference}/timeline");
        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(mine)).StatusCode);
    }

    [Fact]
    public async Task EntryBlueprint_New_Invitee_Reviews_Verifies_And_Explicitly_Accepts()
    {
        const string email = "new-invitee@example.invalid";
        const string password = "InviteSignup!2026";
        const string previewPath = "/api/public/invitations/preview";
        var token = await CreateInvitationAsync(email);

        using var preview = await Client.PostAsJsonAsync(previewPath, new { token });
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        Assert.True(preview.Headers.CacheControl?.NoStore);
        var previewJson = await preview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ComplaintHandler", previewJson.GetProperty("role").GetString());
        Assert.Equal("Tenant A", previewJson.GetProperty("organization").GetString());
        Assert.DoesNotContain(email, previewJson.GetRawText());
        Assert.DoesNotContain(token, previewJson.GetRawText());

        using var wrong = await Client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "other@example.invalid", fullName = "Wrong Account", password,
            confirmPassword = password, invitationToken = token
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);

        using var registered = await Client.PostAsJsonAsync("/api/auth/register", new
        {
            email, fullName = "New Invitee", password,
            confirmPassword = password, invitationToken = token
        });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);
        var verification = new Uri(Regex.Match(WebUtility.HtmlDecode(_emailService.LastHtmlBody), "href=\"([^\"]+)\"").Groups[1].Value);
        Assert.Equal("#invitation=" + token, verification.Fragment);
        var code = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(verification.Query);
        using var verificationResult = await Client.PostAsJsonAsync("/api/auth/confirm-email", new
        {
            userId = code["userId"].ToString(), token = code["token"].ToString()
        });
        Assert.Equal(HttpStatusCode.OK, verificationResult.StatusCode);

        var invitedUserId = int.Parse(code["userId"].ToString());
        using var account = AuthorizedRequestAs(invitedUserId, HttpMethod.Get, "/api/me");
        using var accountResponse = await Client.SendAsync(account);
        var context = await accountResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(context.GetProperty("memberships").EnumerateArray());

        using var otherAccount = AuthorizedRequest(HttpMethod.Post, previewPath);
        otherAccount.Content = JsonContent.Create(new { token });
        using var otherPreview = await Client.SendAsync(otherAccount);
        Assert.False((await otherPreview.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("matchesAccount").GetBoolean());

        using var matchingAccount = AuthorizedRequestAs(invitedUserId, HttpMethod.Post, previewPath);
        matchingAccount.Content = JsonContent.Create(new { token });
        using var matchingPreview = await Client.SendAsync(matchingAccount);
        Assert.True((await matchingPreview.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("matchesAccount").GetBoolean());

        using var accept = AuthorizedRequestAs(invitedUserId, HttpMethod.Post, "/api/organizations/invitations/accept");
        accept.Content = JsonContent.Create(new { token, role = "Owner" });
        using var accepted = await Client.SendAsync(accept);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var membership = await accepted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("ComplaintHandler", membership.GetProperty("role").GetString());
        using var usedPreview = await Client.PostAsJsonAsync(previewPath, new { token });
        Assert.Equal(HttpStatusCode.NotFound, usedPreview.StatusCode);
    }

    [Fact]
    public async Task EntryBlueprint_Concurrent_Creation_And_Setup_Are_Scoped_And_Audited()
    {
        const string slug = "concurrent-entry";
        using var first = Request();
        using var second = Request();
        var responses = await Task.WhenAll(Client.SendAsync(first), Client.SendAsync(second));
        var created = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var organization = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, organization.GetProperty("setupCompletedAt").ValueKind);
        var id = organization.GetProperty("id").GetInt32();

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.Equal(1, await db.OrganizationMemberships.CountAsync(m => m.OrganizationId == id && m.Role == "Owner" && m.UserId == _userId));
        Assert.Equal("Public description", await db.Organizations.Where(o => o.Id == id).Select(o => o.Description).SingleAsync());
        Assert.Equal(1, await db.OrganizationAuditEvents.CountAsync(a => a.OrganizationId == id && a.EventType == "OrganizationCreated"));

        var administrator = await CreateMemberAsync("OrganizationAdministrator", id);
        var path = $"/api/organizations/{id}/setup/complete";
        using var denied = AuthorizedRequestAs(administrator.UserId, HttpMethod.Post, path);
        Assert.Equal(HttpStatusCode.Forbidden, (await Client.SendAsync(denied)).StatusCode);

        using var complete = AuthorizedRequest(HttpMethod.Post, path);
        using var completed = await Client.SendAsync(complete);
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        using var repeat = AuthorizedRequest(HttpMethod.Post, path);
        using var repeated = await Client.SendAsync(repeat);
        Assert.Equal(await completed.Content.ReadAsStringAsync(), await repeated.Content.ReadAsStringAsync());
        Assert.Equal(1, await db.OrganizationAuditEvents.CountAsync(a => a.OrganizationId == id && a.EventType == "OrganizationSetupCompleted"));

        HttpRequestMessage Request()
        {
            var request = AuthorizedRequest(HttpMethod.Post, "/api/organizations");
            request.Content = JsonContent.Create(new
            {
                name = "Entry Organization", slug, description = " Public description ",
                publicContactEmail = "support@example.invalid", role = "Administrator"
            });
            return request;
        }
    }

    [Fact]
    public async Task Guest_Submission_Is_Disabled_By_Default()
    {
        var response = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { subject = "Guest issue", description = "A guest complaint.", guestName = "Guest User", guestEmail = "guest@example.com" });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Guest_Can_Submit_When_Enabled_And_Receives_Opaque_Unique_Reference()
    {
        using (var enable = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            enable.Content = JsonContent.Create(new { allowRegisteredSubmissions = true, allowGuestSubmissions = true });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(enable)).StatusCode);
        }

        var first = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { subject = "Public portal issue", description = "The service is unavailable.", guestName = "Guest User", guestEmail = "guest@example.com" });
        var second = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { subject = "Second public issue", description = "The service is unavailable.", guestName = "Guest User", guestEmail = "guest@example.com" });
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);

        using var firstDocument = JsonDocument.Parse(await first.Content.ReadAsStringAsync());
        using var secondDocument = JsonDocument.Parse(await second.Content.ReadAsStringAsync());
        var firstReference = firstDocument.RootElement.GetProperty("reference").GetString();
        var secondReference = secondDocument.RootElement.GetProperty("reference").GetString();
        Assert.NotNull(firstReference);
        Assert.NotNull(secondReference);
        Assert.Matches("^CMP-[A-F0-9]{32}$", firstReference!);
        Assert.NotEqual(firstReference, secondReference);
        Assert.False(firstDocument.RootElement.TryGetProperty("id", out _));

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var stored = await db.Complaints.Where(c => c.PublicReference == firstReference).SingleAsync();
        Assert.Null(stored.SubmittedByUserId);
        Assert.Equal("Guest User", stored.GuestName);
        Assert.Equal("guest@example.com", stored.GuestEmail);
        Assert.Equal(_organizationAId, stored.OrganizationId);
    }

    [Fact]
    public async Task Guest_Submission_Requires_Valid_Contact_Details()
    {
        using var enable = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings");
        enable.Content = JsonContent.Create(new { allowRegisteredSubmissions = true, allowGuestSubmissions = true });
        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(enable)).StatusCode);

        var response = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { subject = "Guest issue", description = "A guest complaint.", guestName = "Guest User", guestEmail = "not-an-email" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }


    [Fact]
    public async Task Guest_Submission_Returns_OneTime_Access_Token_And_Stores_Only_Hash()
    {
        using (var enable = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            enable.Content = JsonContent.Create(new { allowRegisteredSubmissions = true, allowGuestSubmissions = true });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(enable)).StatusCode);
        }
        var response = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { subject = "Guest access test", description = "Private guest complaint.", guestName = "Guest User", guestEmail = "guest-access@example.com" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var reference = doc.RootElement.GetProperty("reference").GetString()!;
        var token = doc.RootElement.GetProperty("guestAccessToken").GetString()!;
        Assert.False(string.IsNullOrWhiteSpace(token));
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var access = await db.ComplaintGuestAccesses.SingleAsync(a => a.Complaint.PublicReference == reference);
        Assert.NotEqual(token, access.TokenHash);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(token))), access.TokenHash);
        Assert.Null(access.RevokedAt);
        Assert.True(access.ExpiresAt > DateTime.UtcNow);
    }

    [Fact]
    public async Task Analytics_FiltersAllAggregatesAndComplaintDrilldownsInTheSameCohort()
    {
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var admin = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        var now = DateTime.UtcNow.Date.AddDays(-3);
        int departmentId;
        int otherDepartmentId;
        int categoryId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var department = new OrganizationDepartment { OrganizationId = _organizationAId, Name = "Analytics department", Code = "ANALYTICS" };
            var otherDepartment = new OrganizationDepartment { OrganizationId = _organizationBId, Name = "Other organization", Code = "OTHER" };
            var category = new ComplaintCategory { OrganizationId = _organizationAId, Name = "Analytics category", Code = "ANALYTICS" };
            var workflow = new WorkflowDefinition { OrganizationId = _organizationAId, Name = "Analytics workflow" };
            db.AddRange(department, otherDepartment, category, workflow);
            await db.SaveChangesAsync();
            var resolved = new WorkflowState
            {
                WorkflowDefinitionId = workflow.Id, Name = "Outcome supplied", Code = "OUTCOME", LifecycleStage = "Resolved"
            };
            db.Add(resolved);
            await db.SaveChangesAsync();
            foreach (var duration in new[] { 1, 2, 9 })
            {
                var complaint = new Complaint
                {
                    OrganizationId = _organizationAId, DepartmentId = department.Id, CategoryId = category.Id,
                    AssignedToUserId = handler.UserId, Subject = $"Filtered case {duration}", Priority = "High",
                    Status = resolved.Name, WorkflowStateId = resolved.Id, SubmittedAt = now, ResolvedAt = now.AddHours(duration)
                };
                db.Add(complaint);
                await db.SaveChangesAsync();
                db.ComplaintLifecycleHistory.Add(new ComplaintLifecycleHistory
                {
                    OrganizationId = _organizationAId, ComplaintId = complaint.Id, ActorUserId = _userId,
                    ToWorkflowStateId = resolved.Id, EventType = "Resolved", OccurredAt = now.AddHours(duration)
                });
            }
            db.Complaints.Add(new Complaint
            {
                OrganizationId = _organizationAId, DepartmentId = department.Id, CategoryId = category.Id,
                Subject = "Open and unassigned case", Priority = "Normal", SubmittedAt = now
            });
            await db.SaveChangesAsync();
            (departmentId, otherDepartmentId, categoryId) = (department.Id, otherDepartment.Id, category.Id);
        }

        var root = $"/api/organizations/{_organizationAId}";
        var dateRange = $"from={now:yyyy-MM-dd}&to={now:yyyy-MM-dd}";
        var cohort = $"{dateRange}&departmentId={departmentId}&categoryId={categoryId}&handlerId={handler.UserId}&priority=High&status=Outcome%20supplied";
        using var report = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequestAs(admin.UserId, HttpMethod.Get, $"{root}/reports/summary?{cohort}"));
        var results = report.RootElement;
        Assert.Equal(3, results.GetProperty("totalComplaints").GetInt32());
        Assert.Equal(0, results.GetProperty("openComplaints").GetInt32());
        Assert.Equal(3, results.GetProperty("currentlyResolvedComplaints").GetInt32());
        Assert.Equal(3, results.GetProperty("dailySubmissionTrend")[0].GetProperty("count").GetInt32());
        var performance = results.GetProperty("resolutionPerformance");
        Assert.Equal(4, performance.GetProperty("averageHoursToFirstResolution").GetDouble(), 5);
        Assert.Equal(2, performance.GetProperty("medianHoursToFirstResolution").GetDouble(), 5);
        using var records = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequestAs(admin.UserId, HttpMethod.Get, $"{root}/work-queue?{cohort}&focus=resolved"));
        Assert.Equal(3, records.RootElement.GetProperty("items").GetArrayLength());
        using var awaitingAssignment = await SendAdministrationRequest(HttpStatusCode.OK, AuthorizedRequest(HttpMethod.Get,
            $"{root}/reports/summary?{dateRange}&departmentId={departmentId}&handlerId=0"));
        Assert.Equal(1, awaitingAssignment.RootElement.GetProperty("openComplaints").GetInt32());
        Assert.Equal(1, awaitingAssignment.RootElement.GetProperty("byDepartment")[0].GetProperty("openCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, awaitingAssignment.RootElement.GetProperty("resolutionPerformance")
            .GetProperty("medianHoursToFirstResolution").ValueKind);

        using var options = await SendAdministrationRequest(HttpStatusCode.OK, AuthorizedRequest(HttpMethod.Get, $"{root}/reports/filters"));
        Assert.Equal(departmentId, Assert.Single(options.RootElement.GetProperty("departments").EnumerateArray()).GetProperty("id").GetInt32());
        Assert.Equal(handler.UserId, Assert.Single(options.RootElement.GetProperty("handlers").EnumerateArray()).GetProperty("id").GetInt32());
        using var empty = await SendAdministrationRequest(HttpStatusCode.OK, AuthorizedRequest(HttpMethod.Get,
            $"{root}/reports/summary?{dateRange}&departmentId={otherDepartmentId}"));
        Assert.Equal(0, empty.RootElement.GetProperty("totalComplaints").GetInt32());
        using var invalid = await SendAdministrationRequest(HttpStatusCode.BadRequest,
            AuthorizedRequest(HttpMethod.Get, $"{root}/reports/summary?handlerId=-1"));
        using var denied = await SendAdministrationRequest(HttpStatusCode.Forbidden,
            AuthorizedRequestAs(handler.UserId, HttpMethod.Get, $"{root}/reports/filters"));
        using var reportDenied = await SendAdministrationRequest(HttpStatusCode.Forbidden,
            AuthorizedRequestAs(handler.UserId, HttpMethod.Get, $"{root}/reports/summary?{cohort}"));
    }

    [Fact]
    public async Task Analytics_ActivityFollowsCurrentAssignmentAndExcludesPrivateContent()
    {
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var otherHandler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var now = DateTime.UtcNow;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var assigned = await db.Complaints.SingleAsync(c => c.Id == _complaintAId);
            assigned.AssignedToUserId = handler.UserId;
            var other = new Complaint
            {
                OrganizationId = _organizationAId, AssignedToUserId = otherHandler.UserId, Subject = "Other handler complaint",
                SubmittedAt = now
            };
            db.Add(other);
            await db.SaveChangesAsync();
            db.ComplaintMessages.AddRange(
                new ComplaintMessage
                {
                    OrganizationId = _organizationAId, ComplaintId = assigned.Id, MessageType = "ComplainantResponse",
                    Body = "Reply body must stay in the case", CreatedAt = now.AddSeconds(1)
                },
                new ComplaintMessage
                {
                    OrganizationId = _organizationAId, ComplaintId = assigned.Id, MessageType = "InternalNote",
                    Body = "Private note", CreatedAt = now.AddSeconds(3)
                });
            db.OrganizationAuditEvents.AddRange(
                new OrganizationAuditEvent
                {
                    OrganizationId = _organizationAId, EventType = "MembershipInvitationCreated",
                    TargetEmail = "private-invite@example.invalid", OccurredAt = now.AddSeconds(2)
                },
                new OrganizationAuditEvent
                {
                    OrganizationId = _organizationBId, EventType = "MembershipInvitationDeliveryFailed",
                    OccurredAt = now.AddSeconds(4)
                });
            await db.SaveChangesAsync();
        }

        var path = $"/api/organizations/{_organizationAId}/workspace/activity";
        using var mine = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequestAs(handler.UserId, HttpMethod.Get, path));
        Assert.Equal("ComplainantResponse", mine.RootElement[0].GetProperty("kind").GetString());
        Assert.All(mine.RootElement.EnumerateArray(), row => Assert.Equal(_complaintAId, row.GetProperty("complaintId").GetInt32()));
        Assert.DoesNotContain("Reply body", mine.RootElement.GetRawText());
        Assert.DoesNotContain("InternalNote", mine.RootElement.GetRawText());

        using var owner = await SendAdministrationRequest(HttpStatusCode.OK, AuthorizedRequest(HttpMethod.Get, path));
        Assert.Equal("MembershipInvitationCreated", owner.RootElement[0].GetProperty("kind").GetString());
        Assert.DoesNotContain("private-invite", owner.RootElement.GetRawText());
        Assert.DoesNotContain("MembershipInvitationDeliveryFailed", owner.RootElement.GetRawText());
        Assert.Contains("Other handler complaint", owner.RootElement.GetRawText());
        Assert.DoesNotContain("Tenant B complaint", owner.RootElement.GetRawText());

        using var denied = await SendAdministrationRequest(HttpStatusCode.Forbidden, AuthorizedRequestAs(handler.UserId,
            HttpMethod.Get, $"/api/organizations/{_organizationBId}/workspace/activity"));
    }

    [Fact]
    public async Task OrganizationAdministration_ProfileChangesReachOnlyTheCorrectPublicPortal()
    {
        var admin = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var profilePath = $"/api/organizations/{_organizationAId}/profile";
        var portalPath = $"/api/public/organizations/{_organizationASlug}/submission-options";
        var changes = new
        {
            name = " Updated Tenant A ",
            description = " How to reach the complaints office ",
            website = "https://example.invalid/help",
            publicContactEmail = "help@example.invalid"
        };

        using var initial = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequest(HttpMethod.Get, profilePath));
        Assert.Equal("Tenant A", initial.RootElement.GetProperty("name").GetString());
        using var denied = await SendAdministrationRequest(HttpStatusCode.Forbidden,
            AuthorizedRequestAs(handler.UserId, HttpMethod.Put, profilePath), changes);
        using var crossTenant = await SendAdministrationRequest(HttpStatusCode.Forbidden,
            AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationBId}/profile"), changes);
        using var invalidSite = await SendAdministrationRequest(HttpStatusCode.BadRequest,
            AuthorizedRequest(HttpMethod.Put, profilePath), changes with { website = "javascript:alert(1)" });
        using var invalidContact = await SendAdministrationRequest(HttpStatusCode.BadRequest,
            AuthorizedRequest(HttpMethod.Put, profilePath), changes with { publicContactEmail = "Contact <help@example.invalid>" });

        using var saved = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequestAs(admin.UserId, HttpMethod.Put, profilePath), changes);
        Assert.Equal(_organizationASlug, saved.RootElement.GetProperty("slug").GetString());
        Assert.Equal("Updated Tenant A", saved.RootElement.GetProperty("name").GetString());

        using var portal = await SendAdministrationRequest(HttpStatusCode.OK, new HttpRequestMessage(HttpMethod.Get, portalPath));
        Assert.Equal("Updated Tenant A", portal.RootElement.GetProperty("name").GetString());
        Assert.Equal("How to reach the complaints office", portal.RootElement.GetProperty("description").GetString());
        Assert.Equal(changes.website, portal.RootElement.GetProperty("website").GetString());
        Assert.Equal(changes.publicContactEmail, portal.RootElement.GetProperty("publicContactEmail").GetString());
        Assert.True(portal.RootElement.GetProperty("allowRegisteredSubmissions").GetBoolean());
        Assert.False(portal.RootElement.GetProperty("allowGuestSubmissions").GetBoolean());

        using var otherPortal = await SendAdministrationRequest(HttpStatusCode.OK, new HttpRequestMessage(HttpMethod.Get,
            $"/api/public/organizations/{_organizationBSlug}/submission-options"));
        Assert.Equal("Tenant B", otherPortal.RootElement.GetProperty("name").GetString());
        Assert.Equal(JsonValueKind.Null, otherPortal.RootElement.GetProperty("description").ValueKind);
        using var memberships = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequest(HttpMethod.Get, "/api/organizations"));
        Assert.Equal("Updated Tenant A", Assert.Single(memberships.RootElement.EnumerateArray()).GetProperty("name").GetString());

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var audit = await db.OrganizationAuditEvents.SingleAsync(e => e.EventType == "OrganizationProfileUpdated");
        Assert.Equal(admin.UserId, audit.ActorUserId);
        Assert.Equal(_organizationAId, audit.OrganizationId);
    }

    [Fact]
    public async Task OrganizationAdministration_PriorityOptionsPreserveIntakeAndExistingCases()
    {
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var complainant = await CreateMemberAsync("Complainant", _organizationAId);
        var otherOwner = await CreateMemberAsync("Owner", _organizationBId);
        var configuration = $"/api/organizations/{_organizationAId}/priority-options";
        var casePriority = $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/priority";
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var existing = await db.Complaints.SingleAsync(c => c.Id == _complaintAId);
            existing.AssignedToUserId = handler.UserId;
            existing.Priority = "Low";
            await db.SaveChangesAsync();
        }

        using var defaults = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequestAs(handler.UserId, HttpMethod.Get, configuration));
        Assert.Equal(4, defaults.RootElement.GetArrayLength());
        Assert.All(defaults.RootElement.EnumerateArray(), option => Assert.True(option.GetProperty("isActive").GetBoolean()));

        var options = new[]
        {
            new { priority = "Low", label = "Routine", description = "", displayOrder = 4, isActive = false },
            new { priority = "Normal", label = "Standard", description = "", displayOrder = 3, isActive = true },
            new { priority = "High", label = "Time sensitive", description = "Address promptly", displayOrder = 1, isActive = true },
            new { priority = "Urgent", label = "Critical", description = "", displayOrder = 2, isActive = true }
        };
        using var handlerDenied = await SendAdministrationRequest(HttpStatusCode.Forbidden,
            AuthorizedRequestAs(handler.UserId, HttpMethod.Put, configuration), options);
        using var complainantDenied = await SendAdministrationRequest(HttpStatusCode.Forbidden,
            AuthorizedRequestAs(complainant.UserId, HttpMethod.Get, configuration));
        using var crossTenant = await SendAdministrationRequest(HttpStatusCode.Forbidden,
            AuthorizedRequestAs(otherOwner.UserId, HttpMethod.Put, configuration), options);

        var invalid = options.Select(option => option.priority == "Normal" ? option with { isActive = false } : option);
        using var normalRequired = await SendAdministrationRequest(HttpStatusCode.BadRequest,
            AuthorizedRequest(HttpMethod.Put, configuration), invalid);
        using var saved = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequest(HttpMethod.Put, configuration), options);
        Assert.Equal("Time sensitive", saved.RootElement[0].GetProperty("label").GetString());

        using var visible = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequestAs(handler.UserId, HttpMethod.Get, configuration));
        Assert.Equal("Address promptly", visible.RootElement[0].GetProperty("description").GetString());
        Assert.False(visible.RootElement[3].GetProperty("isActive").GetBoolean());
        using var otherOptions = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequestAs(otherOwner.UserId, HttpMethod.Get, $"/api/organizations/{_organizationBId}/priority-options"));
        Assert.Equal("Low", otherOptions.RootElement[0].GetProperty("label").GetString());
        Assert.True(otherOptions.RootElement[0].GetProperty("isActive").GetBoolean());

        using var historical = await SendAdministrationRequest(HttpStatusCode.OK, AuthorizedRequestAs(handler.UserId,
            HttpMethod.Get, $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}"));
        Assert.Equal("Low", historical.RootElement.GetProperty("priority").GetString());
        using var promoted = await SendAdministrationRequest(HttpStatusCode.OK,
            AuthorizedRequestAs(handler.UserId, HttpMethod.Patch, casePriority), new { priority = "High" });
        using var disabled = await SendAdministrationRequest(HttpStatusCode.BadRequest,
            AuthorizedRequestAs(handler.UserId, HttpMethod.Patch, casePriority), new { priority = "Low" });

        using var intake = await SendAdministrationRequest(HttpStatusCode.Created, AuthorizedRequestAs(complainant.UserId,
            HttpMethod.Post, $"/api/public/organizations/{_organizationASlug}/complaints"),
            new { subject = "Priority defaults", description = "Intake uses the standard level." });
        var reference = intake.RootElement.GetProperty("reference").GetString();
        using var readScope = Factory.Services.CreateScope();
        var readDb = readScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.Equal("Normal", await readDb.Complaints.Where(c => c.PublicReference == reference).Select(c => c.Priority).SingleAsync());
        Assert.Equal("High", await readDb.Complaints.Where(c => c.Id == _complaintAId).Select(c => c.Priority).SingleAsync());
        var history = await readDb.ComplaintPriorityHistory.SingleAsync(h => h.ComplaintId == _complaintAId);
        Assert.Equal("Low", history.PreviousPriority);
        Assert.Equal("High", history.NewPriority);
        Assert.True(await readDb.OrganizationAuditEvents.AnyAsync(e =>
            e.EventType == "OrganizationPriorityOptionsUpdated" && e.OrganizationId == _organizationAId));
    }

    private async Task<JsonDocument> SendAdministrationRequest(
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Followup_PublicTimelineAndEvidenceKeepStaffDetailsPrivate(bool guest)
    {
        var submitter = guest ? (int?)null : await CreateConfirmedUserAsync("followup-submitter@example.invalid");
        var organizationPath = $"/api/organizations/{_organizationAId}";
        using var policy = await Send(AuthorizedRequest(HttpMethod.Put, organizationPath + "/sla-policy"),
            HttpStatusCode.OK, new { isActive = true, responseTargetMinutes = 30, resolutionTargetMinutes = 60 });
        if (guest)
        {
            using var enabled = await Send(AuthorizedRequest(HttpMethod.Put, organizationPath + "/complaint-submission-settings"),
                HttpStatusCode.OK, new { allowRegisteredSubmissions = true, allowGuestSubmissions = true });
        }

        var submissionPath = $"/api/public/organizations/{_organizationASlug}/complaints";
        using var submission = await Send(submitter is int submitterId
            ? AuthorizedRequestAs(submitterId, HttpMethod.Post, submissionPath)
            : new HttpRequestMessage(HttpMethod.Post, submissionPath),
            HttpStatusCode.Created,
            new { subject = "Follow-up case", description = "Evidence for an issue.", guestName = "Test guest", guestEmail = "guest@example.invalid" });
        var reference = submission.RootElement.GetProperty("reference").GetString();
        var guestToken = submission.RootElement.GetProperty("guestAccessToken").GetString();
        var publicPath = $"/api/public/complaints/{reference}";
        int complaintId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var complaint = await db.Complaints.SingleAsync(c => c.PublicReference == reference);
            complaintId = complaint.Id;
            var cycle = await db.ComplaintSlas.SingleAsync(s => s.ComplaintId == complaintId);
            db.ComplaintSlaEscalations.Add(new ComplaintSlaEscalation
            {
                OrganizationId = _organizationAId, ComplaintId = complaintId, ComplaintSlaId = cycle.Id,
                DeadlineType = "Response", DueAt = cycle.ResponseDueAt, EscalatedAt = cycle.ResponseDueAt.AddSeconds(1)
            });
            await db.SaveChangesAsync();
        }

        var staffPath = organizationPath + $"/complaints/{complaintId}";
        using var privateNote = await Send(AuthorizedRequest(HttpMethod.Post, staffPath + "/messages"),
            HttpStatusCode.Created, new { messageType = "InternalNote", body = "Restricted staff note." });
        using var reply = await Send(AuthorizedRequest(HttpMethod.Post, staffPath + "/messages"),
            HttpStatusCode.Created, new { messageType = "PublicReply", body = "Your issue was addressed." });
        using var resolved = await Send(AuthorizedRequest(HttpMethod.Patch, staffPath + "/status"),
            HttpStatusCode.OK, new { status = "Resolved", reason = "Internal decision reason.", resolutionSummary = "Internal resolution summary." });

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            db.ComplaintMessages.AddRange(Enumerable.Range(1, 20).Select(number => new ComplaintMessage
            {
                OrganizationId = _organizationAId, ComplaintId = complaintId, AuthorUserId = _userId,
                Body = $"Public follow-up {number}", MessageType = "PublicReply", CreatedAt = DateTime.UtcNow.AddSeconds(number)
            }));
            await db.SaveChangesAsync();
        }

        using var publicUpload = await Upload(PublicRequest(HttpMethod.Post, "/attachments"), "evidence.txt");
        using var internalUpload = await Upload(AuthorizedRequest(HttpMethod.Post, staffPath + "/attachments?visibility=Internal"), "internal.txt");
        var evidenceId = publicUpload.RootElement.GetProperty("id").GetInt64();
        var internalId = internalUpload.RootElement.GetProperty("id").GetInt64();
        using var files = await Send(PublicRequest(HttpMethod.Get, "/attachments"), HttpStatusCode.OK);
        Assert.Equal("evidence.txt", Assert.Single(files.RootElement.EnumerateArray()).GetProperty("originalFileName").GetString());
        using var downloadRequest = PublicRequest(HttpMethod.Get, $"/attachments/{evidenceId}");
        using var download = await Client.SendAsync(downloadRequest);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("Test evidence.", await download.Content.ReadAsStringAsync());
        using var restricted = await Send(PublicRequest(HttpMethod.Get, $"/attachments/{internalId}"), HttpStatusCode.NotFound);

        using var page = await Send(PublicRequest(HttpMethod.Get, "/timeline"), HttpStatusCode.OK);
        Assert.Equal("Resolved", page.RootElement.GetProperty("status").GetString());
        Assert.Equal(20, page.RootElement.GetProperty("items").GetArrayLength());
        var cursor = page.RootElement.GetProperty("nextCursor").GetString();
        Assert.NotNull(cursor);
        using var invalidCursor = await Send(PublicRequest(HttpMethod.Get, "/timeline?before=not-a-valid-cursor"), HttpStatusCode.BadRequest);
        using var older = await Send(PublicRequest(HttpMethod.Get, "/timeline?before=" + Uri.EscapeDataString(cursor)), HttpStatusCode.OK);
        var lastPage = older.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(3, lastPage.Length);
        Assert.Equal(new[] { "StatusChanged", "PublicReply", "Submitted" }, lastPage.Select(item => item.GetProperty("kind").GetString()));
        Assert.Contains("Your issue was addressed.", older.RootElement.GetRawText());
        Assert.DoesNotContain("Restricted staff note.", page.RootElement.GetRawText() + older.RootElement.GetRawText());
        Assert.DoesNotContain("Internal resolution summary.", older.RootElement.GetRawText());
        Assert.DoesNotContain("Internal decision reason.", older.RootElement.GetRawText());
        Assert.False(lastPage[0].TryGetProperty("actorUserId", out _));
        using var anonymous = await Send(new HttpRequestMessage(HttpMethod.Get, publicPath + "/timeline"), HttpStatusCode.NotFound);
        using var otherAccount = await Send(AuthorizedRequest(HttpMethod.Get, publicPath + "/timeline"), HttpStatusCode.NotFound);

        using var activity = await Send(AuthorizedRequest(HttpMethod.Get, staffPath + "/activity"), HttpStatusCode.OK);
        var entries = activity.RootElement.GetProperty("items").EnumerateArray().ToArray();
        Assert.Contains(entries, item => item.GetProperty("eventType").GetString() == "SlaEscalated");
        Assert.Contains(entries, item => item.GetProperty("eventType").GetString() == "InternalNote" &&
            item.GetProperty("visibility").GetString() == "Internal");
        Assert.Contains(entries, item => item.GetProperty("resolutionSummary").GetString() == "Internal resolution summary.");
        Assert.Contains(entries, item => item.GetProperty("detail").GetString() == "internal.txt" &&
            item.GetProperty("visibility").GetString() == "Internal");
        using var sla = await Send(AuthorizedRequest(HttpMethod.Get, staffPath + "/sla"), HttpStatusCode.OK);
        Assert.True(sla.RootElement.GetProperty("hasSla").GetBoolean());

        HttpRequestMessage PublicRequest(HttpMethod method, string suffix)
        {
            if (submitter is int userId) return AuthorizedRequestAs(userId, method, publicPath + suffix);
            var request = new HttpRequestMessage(method, publicPath + suffix);
            request.Headers.Add("X-Guest-Access-Token", guestToken);
            return request;
        }

        async Task<JsonDocument> Upload(HttpRequestMessage request, string name)
        {
            var content = new MultipartFormDataContent();
            content.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("Test evidence.")), "file", name);
            request.Content = content;
            return await Send(request, HttpStatusCode.Created);
        }

        async Task<JsonDocument> Send(HttpRequestMessage request, HttpStatusCode expected, object? body = null)
        {
            using (request)
            {
                if (body is not null) request.Content = JsonContent.Create(body);
                using var response = await Client.SendAsync(request);
                Assert.True(response.StatusCode == expected, $"{request.Method} {request.RequestUri?.AbsolutePath}: expected {expected}, received {response.StatusCode}");
                var text = await response.Content.ReadAsStringAsync();
                return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
            }
        }
    }

    [Fact]
    public async Task Onboarding_PublishesWorkflowRevisionsAndTracksHandlerInvitation()
    {
        const string slug = "workflow-onboarding";
        const string handlerEmail = "onboarding-handler@example.invalid";
        var owner = await CreateConfirmedUserAsync("onboarding-owner@example.invalid");
        var handler = await CreateConfirmedUserAsync(handlerEmail);
        using var created = await Send(HttpMethod.Post, "/api/organizations", owner,
            HttpStatusCode.Created, new { name = "Workflow Onboarding", slug });
        var organizationId = created.RootElement.GetProperty("id").GetInt32();
        Assert.Equal("Owner", created.RootElement.GetProperty("role").GetString());
        var basePath = $"/api/organizations/{organizationId}";
        var administrator = await CreateMemberAsync("OrganizationAdministrator", organizationId);

        using var settings = await Send(HttpMethod.Put, basePath + "/complaint-submission-settings", owner,
            HttpStatusCode.OK, new { allowRegisteredSubmissions = true, allowGuestSubmissions = true });
        using var standard = await Send(HttpMethod.Post, basePath + "/workflows/publish", owner,
            HttpStatusCode.Created, new { useStandard = true });
        var standardId = standard.RootElement.GetProperty("id").GetInt32();

        using var first = await Send(HttpMethod.Post, basePath + "/complaints", owner,
            HttpStatusCode.Created, new { subject = "Original case", description = "Submitted before the revision." });
        var oldComplaintId = first.RootElement.GetProperty("id").GetInt32();
        Assert.Equal("Submitted", first.RootElement.GetProperty("status").GetString());

        using var invited = await Send(HttpMethod.Post, basePath + "/invitations", owner,
            HttpStatusCode.Accepted, new { email = handlerEmail, role = "ComplaintHandler" });
        var inviteToken = ExtractInvitationToken(_emailService.LastHtmlBody);
        using var pending = await Send(HttpMethod.Get, basePath + "/invitations?includeHistory=true", owner, HttpStatusCode.OK);
        Assert.Equal("Pending", Assert.Single(pending.RootElement.EnumerateArray()).GetProperty("status").GetString());
        using var accepted = await Send(HttpMethod.Post, "/api/organizations/invitations/accept", handler,
            HttpStatusCode.OK, new { token = inviteToken });
        using var history = await Send(HttpMethod.Get, basePath + "/invitations?includeHistory=true", owner, HttpStatusCode.OK);
        var invitation = Assert.Single(history.RootElement.EnumerateArray());
        Assert.Equal("Accepted", invitation.GetProperty("status").GetString());
        Assert.False(invitation.TryGetProperty("tokenHash", out _));

        var revision = new
        {
            expectedIntakeWorkflowId = standardId,
            name = "Facilities workflow",
            states = new[]
            {
                new { key = "received", name = "Received at desk", lifecycleStage = "Active", isInitial = true },
                new { key = "resolved", name = "Work completed", lifecycleStage = "Resolved", isInitial = false }
            },
            transitions = new[] { new { fromKey = "received", toKey = "resolved" } }
        };
        await Send(HttpMethod.Post, basePath + "/workflows/publish", handler, HttpStatusCode.Forbidden, revision);
        await Send(HttpMethod.Post, basePath + "/workflows/publish", owner, HttpStatusCode.BadRequest,
            revision with { transitions = [new { fromKey = "resolved", toKey = "received" }] });
        using var published = await Send(HttpMethod.Post, basePath + "/workflows/publish", owner, HttpStatusCode.Created, revision);
        var revisionId = published.RootElement.GetProperty("id").GetInt32();
        await Send(HttpMethod.Post, basePath + "/workflows/publish", owner, HttpStatusCode.Conflict, revision);

        using var definitions = await Send(HttpMethod.Get, basePath + "/workflows", owner, HttpStatusCode.OK);
        var active = Assert.Single(definitions.RootElement.EnumerateArray(), w => w.GetProperty("isCurrentIntake").GetBoolean());
        Assert.Equal(revisionId, active.GetProperty("id").GetInt32());
        var standardRow = Assert.Single(definitions.RootElement.EnumerateArray(), w => w.GetProperty("id").GetInt32() == standardId);
        Assert.True(standardRow.GetProperty("isActive").GetBoolean());
        var standardInitial = Assert.Single(standardRow.GetProperty("states").EnumerateArray(), s => s.GetProperty("isInitial").GetBoolean());
        await Send(HttpMethod.Patch, basePath + $"/workflows/states/{standardInitial.GetProperty("id").GetInt32()}/lifecycle-stage",
            owner, HttpStatusCode.Conflict, new { lifecycleStage = "Closed" });

        using var publicSubmission = await Send(HttpMethod.Post, $"/api/public/organizations/{slug}/complaints", owner,
            HttpStatusCode.Created, new { subject = "Test portal case", description = "Submitted after publication." });
        Assert.Equal("Submitted", publicSubmission.RootElement.GetProperty("status").GetString());

        var assignmentPath = basePath + $"/complaints/{oldComplaintId}/assignment";
        await Send(HttpMethod.Patch, assignmentPath, owner, HttpStatusCode.Forbidden, new { assignedToUserId = handler });
        using var assigned = await Send(HttpMethod.Patch, assignmentPath, administrator.UserId,
            HttpStatusCode.OK, new { assignedToUserId = handler });
        using var oldResolution = await Send(HttpMethod.Patch, basePath + $"/complaints/{oldComplaintId}/status", handler,
            HttpStatusCode.OK, new { status = "Resolved", resolutionSummary = "The case was addressed." });
        Assert.Equal("Resolved", oldResolution.RootElement.GetProperty("status").GetString());

        async Task<JsonDocument> Send(HttpMethod method, string path, int userId, HttpStatusCode expected, object? body = null)
        {
            using var request = AuthorizedRequestAs(userId, method, path);
            if (body is not null) request.Content = JsonContent.Create(body);
            using var response = await Client.SendAsync(request);
            var content = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == expected, $"{method} {path}: expected {expected}, received {response.StatusCode}");
            return JsonDocument.Parse(string.IsNullOrWhiteSpace(content) ? "{}" : content);
        }
    }

    [Fact]
    public async Task Onboarding_WorkflowMigrationAppliesToCleanDatabase()
    {
        var migrationDatabase = _sqlServer.NewDatabaseName("Migrations");
        var options = new DbContextOptionsBuilder<ComplaintDbContext>()
            .UseSqlServer(_sqlServer.ConnectionStringFor(migrationDatabase)).Options;
        await using var db = new ComplaintDbContext(options);
        await db.Database.MigrateAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Contains("20261123160000_PublishComplaintWorkflowRevisions", await db.Database.GetAppliedMigrationsAsync());
        const string previous = "20261124092722_AddAccountAndAnonymousComplaintAccess";
        var migrator = db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>();
        await migrator.MigrateAsync(previous);
        Assert.Single(await db.Database.GetPendingMigrationsAsync());
        await migrator.MigrateAsync();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task Workspace_ScopesCountsQueuesAndPersonalCases()
    {
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var otherHandler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var submitter = await CreateConfirmedUserAsync("workspace-submitter@example.invalid");
        var now = DateTime.UtcNow;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var assigned = await db.Complaints.SingleAsync(c => c.Id == _complaintAId);
            assigned.Subject = "Assigned urgent case";
            assigned.Priority = "Urgent";
            assigned.PublicReference = "CMP-WORKSPACEA";
            assigned.AssignedToUserId = handler.UserId;
            assigned.SubmittedByUserId = submitter;
            var policy = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId,
                ResponseTargetMinutes = 30,
                ResolutionTargetMinutes = 120,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.OrganizationSlaPolicies.Add(policy);
            db.Complaints.AddRange(Enumerable.Range(1, 21).Select(number => new Complaint
            {
                OrganizationId = _organizationAId,
                Subject = $"Other handler case {number}",
                Description = "Another assignment.",
                AssignedToUserId = otherHandler.UserId,
                SubmittedAt = now
            }));
            await db.SaveChangesAsync();
            db.ComplaintSlas.Add(new ComplaintSla
            {
                OrganizationId = _organizationAId, ComplaintId = _complaintAId,
                PolicyId = policy.Id, CycleNumber = 1, StartedAt = now.AddHours(-1),
                ResponseDueAt = now.AddMinutes(-30), ResolutionDueAt = now.AddHours(1),
                ResponseTargetMinutes = 30, ResolutionTargetMinutes = 120
            });
            db.ComplaintAssignmentHistory.Add(new ComplaintAssignmentHistory
            {
                OrganizationId = _organizationAId, ComplaintId = _complaintAId,
                AssignedToUserId = handler.UserId, AssignedByUserId = _userId, OccurredAt = now
            });
            db.ComplaintMessages.Add(new ComplaintMessage
            {
                OrganizationId = _organizationAId, ComplaintId = _complaintAId,
                AuthorUserId = handler.UserId, MessageType = "InternalNote", Body = "Staff discussion.", CreatedAt = now
            });
            await db.SaveChangesAsync();
        }

        var root = $"/api/organizations/{_organizationAId}";
        using var workload = await GetJsonAsync(handler.UserId, root + "/workspace");
        foreach (var key in new[] { "total", "open", "overdue", "urgent", "awaitingReply", "newAssignments" })
            Assert.Equal(1, workload.RootElement.GetProperty(key).GetInt32());
        Assert.Equal(_complaintAId, Assert.Single(workload.RootElement.GetProperty("focus").EnumerateArray()).GetProperty("id").GetInt32());

        using var queue = await GetJsonAsync(handler.UserId, root + "/work-queue?focus=overdue&sort=due&priority=Urgent&search=assigned");
        var row = Assert.Single(queue.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("Assigned urgent case", row.GetProperty("subject").GetString());
        Assert.Equal(JsonValueKind.String, row.GetProperty("nextDueAt").ValueKind);
        Assert.Equal(JsonValueKind.String, row.GetProperty("assignedAt").ValueKind);

        using var pageOne = await GetJsonAsync(_userId, root + "/work-queue");
        using var pageTwo = await GetJsonAsync(_userId, root + "/work-queue?page=2");
        var firstPageIds = pageOne.RootElement.GetProperty("items").EnumerateArray().Select(c => c.GetProperty("id").GetInt32()).ToHashSet();
        Assert.Equal(20, firstPageIds.Count);
        Assert.True(pageOne.RootElement.GetProperty("hasMore").GetBoolean());
        Assert.All(pageTwo.RootElement.GetProperty("items").EnumerateArray(), c => Assert.DoesNotContain(c.GetProperty("id").GetInt32(), firstPageIds));

        using var crossTenant = AuthorizedRequestAs(handler.UserId, HttpMethod.Get, $"/api/organizations/{_organizationBId}/workspace");
        using var denied = await Client.SendAsync(crossTenant);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var mine = await GetJsonAsync(submitter, "/api/me/complaints");
        Assert.Equal(1, mine.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(1, mine.RootElement.GetProperty("awaitingReply").GetInt32());
        Assert.Empty(mine.RootElement.GetProperty("recentReplies").EnumerateArray());
        var personal = Assert.Single(mine.RootElement.GetProperty("items").EnumerateArray());
        Assert.Equal("CMP-WORKSPACEA", personal.GetProperty("reference").GetString());
        Assert.DoesNotContain("Staff discussion.", mine.RootElement.GetRawText());

        async Task<JsonDocument> GetJsonAsync(int userId, string path)
        {
            using var request = AuthorizedRequestAs(userId, HttpMethod.Get, path);
            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task Workspace_BackfillLinksOnlyUnstartedSubmissions()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var historical = new Complaint
        {
            OrganizationId = _organizationAId, Subject = "Historical resolution",
            Description = "Preserve the original status.", Status = "Resolved", ResolvedAt = DateTime.UtcNow
        };
        db.Complaints.Add(historical);
        var submitted = await db.Complaints.SingleAsync(c => c.Id == _complaintAId);
        submitted.SubmittedByUserId = _userId;
        await db.SaveChangesAsync();

        var migration = new ComplaintManagement.Api.Migrations.LinkLegacySubmittedComplaintsToWorkflow();
        var operation = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(Assert.Single(migration.UpOperations));
        await db.Database.ExecuteSqlRawAsync(operation.Sql);
        await db.Database.ExecuteSqlRawAsync(operation.Sql);

        await db.Entry(submitted).ReloadAsync();
        await db.Entry(historical).ReloadAsync();
        Assert.NotNull(submitted.WorkflowStateId);
        Assert.StartsWith("CMP-", submitted.PublicReference);
        Assert.Equal("Submitted", submitted.Status);
        Assert.Null(historical.WorkflowStateId);
        Assert.Null(historical.PublicReference);
        Assert.Equal("Resolved", historical.Status);
        Assert.Equal(1, await db.WorkflowDefinitions.CountAsync(w => w.OrganizationId == _organizationAId));
        Assert.Equal(6, await db.WorkflowTransitions.CountAsync(t => t.WorkflowDefinition.OrganizationId == _organizationAId));
    }

    [Fact]
    public async Task ComplaintJourney_RegisteredIntake_TracksAssignedHandlersResolution()
    {
        var submitter = await CreateConfirmedUserAsync("journey-submitter@example.invalid");
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var legacyReader = await CreateMemberAsync("Member", _organizationAId);

        using var portalSubmission = AuthorizedRequestAs(submitter, HttpMethod.Post,
            $"/api/public/organizations/{_organizationASlug}/complaints");
        portalSubmission.Content = JsonContent.Create(new { subject = "Public case", description = "Please investigate." });
        using var memberSubmission = AuthorizedRequest(HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/complaints");
        memberSubmission.Content = JsonContent.Create(new { subject = "Member case", description = "Another complaint." });

        var submissions = await Task.WhenAll(Client.SendAsync(portalSubmission), Client.SendAsync(memberSubmission));
        using var portalResponse = submissions[0];
        using var memberResponse = submissions[1];
        Assert.Equal(HttpStatusCode.Created, portalResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Created, memberResponse.StatusCode);

        using var submitted = JsonDocument.Parse(await portalResponse.Content.ReadAsStringAsync());
        var reference = submitted.RootElement.GetProperty("reference").GetString();
        Assert.Equal(JsonValueKind.Null, submitted.RootElement.GetProperty("guestAccessToken").ValueKind);
        int complaintId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var complaints = await db.Complaints
                .Where(c => c.OrganizationId == _organizationAId &&
                    (c.PublicReference == reference || c.Subject == "Member case"))
                .ToListAsync();
            Assert.Equal(2, complaints.Count);
            var complaint = Assert.Single(complaints, c => c.PublicReference == reference);
            Assert.NotNull(complaint.WorkflowStateId);
            Assert.All(complaints, c => Assert.Equal(complaint.WorkflowStateId, c.WorkflowStateId));
            Assert.Equal(1, await db.WorkflowDefinitions.CountAsync(w => w.OrganizationId == _organizationAId));
            complaintId = complaint.Id;
        }

        var complaintPath = $"/api/organizations/{_organizationAId}/complaints/{complaintId}";
        using var assign = AuthorizedRequest(HttpMethod.Patch, complaintPath + "/assignment");
        assign.Content = JsonContent.Create(new { assignedToUserId = handler.UserId });
        using var assignedResponse = await Client.SendAsync(assign);
        Assert.Equal(HttpStatusCode.OK, assignedResponse.StatusCode);

        using var detailRequest = AuthorizedRequestAs(handler.UserId, HttpMethod.Get, complaintPath);
        using var detailResponse = await Client.SendAsync(detailRequest);
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        using var detail = JsonDocument.Parse(await detailResponse.Content.ReadAsStringAsync());
        Assert.True(detail.RootElement.GetProperty("canWriteStaffMessages").GetBoolean());
        Assert.False(detail.RootElement.GetProperty("canAssign").GetBoolean());
        var resolved = Assert.Single(detail.RootElement.GetProperty("allowedTransitions").EnumerateArray(),
            t => t.GetProperty("lifecycleStage").GetString() == "Resolved");

        await SendHandlerMessage("PublicReply", "We investigated your report.");
        await SendHandlerMessage("InternalNote", "Restricted staff discussion.");
        using var resolve = AuthorizedRequestAs(handler.UserId, HttpMethod.Patch, complaintPath + "/status");
        resolve.Content = JsonContent.Create(new
        {
            targetStateId = resolved.GetProperty("stateId").GetInt32(),
            resolutionSummary = "The reported issue was resolved."
        });
        using var resolutionResponse = await Client.SendAsync(resolve);
        Assert.Equal(HttpStatusCode.OK, resolutionResponse.StatusCode);

        var trackingPath = $"/api/me/complaints/{reference}";
        using var trackingRequest = AuthorizedRequestAs(submitter, HttpMethod.Get, trackingPath);
        using var trackingResponse = await Client.SendAsync(trackingRequest);
        Assert.Equal(HttpStatusCode.OK, trackingResponse.StatusCode);
        Assert.True(trackingResponse.Headers.CacheControl?.NoStore);
        using var tracked = JsonDocument.Parse(await trackingResponse.Content.ReadAsStringAsync());
        Assert.Equal("Resolved", tracked.RootElement.GetProperty("status").GetString());

        using var otherAccount = AuthorizedRequest(HttpMethod.Get, trackingPath);
        using var denied = await Client.SendAsync(otherAccount);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);

        var publicMessagesPath = $"/api/public/complaints/{reference}/messages";
        using var publicMessages = AuthorizedRequestAs(submitter, HttpMethod.Get, publicMessagesPath);
        using var legacyMessages = AuthorizedRequestAs(legacyReader.UserId, HttpMethod.Get, complaintPath + "/messages");
        foreach (var list in new[] { publicMessages, legacyMessages })
        {
            using var response = await Client.SendAsync(list);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var contents = await response.Content.ReadAsStringAsync();
            Assert.Contains("We investigated your report.", contents);
            Assert.DoesNotContain("Restricted staff discussion.", contents);
        }

        using var followUp = AuthorizedRequestAs(submitter, HttpMethod.Post, publicMessagesPath);
        followUp.Content = JsonContent.Create(new { body = "Thank you for the update." });
        using var followUpResponse = await Client.SendAsync(followUp);
        Assert.Equal(HttpStatusCode.Created, followUpResponse.StatusCode);

        async Task SendHandlerMessage(string type, string body)
        {
            using var request = AuthorizedRequestAs(handler.UserId, HttpMethod.Post, complaintPath + "/messages");
            request.Content = JsonContent.Create(new { messageType = type, body });
            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }
    }

    [Fact]
    public async Task Guest_Can_Track_Complaint_With_Token_But_Not_Reference_Alone()
    {
        using (var enable = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            enable.Content = JsonContent.Create(new { allowRegisteredSubmissions = true, allowGuestSubmissions = true });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(enable)).StatusCode);
        }
        var created = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { subject = "Trackable guest complaint", description = "Track securely.", guestName = "Guest User", guestEmail = "tracking@example.com" });
        using var doc = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var reference = doc.RootElement.GetProperty("reference").GetString()!;
        var token = doc.RootElement.GetProperty("guestAccessToken").GetString()!;
        var withoutToken = await Client.GetAsync($"/api/public/complaints/{reference}/guest");
        Assert.Equal(HttpStatusCode.NotFound, withoutToken.StatusCode);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/public/complaints/{reference}/guest");
        request.Headers.Add("X-Guest-Access-Token", token);
        var tracked = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, tracked.StatusCode);
        var body = await tracked.Content.ReadAsStringAsync();
        Assert.Contains("Trackable guest complaint", body);
        Assert.DoesNotContain("tracking@example.com", body);
    }

    [Fact]
    public async Task Invalid_Guest_Token_Cannot_Track_Complaint()
    {
        using (var enable = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            enable.Content = JsonContent.Create(new { allowRegisteredSubmissions = true, allowGuestSubmissions = true });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(enable)).StatusCode);
        }
        var created = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { subject = "Token validation", description = "Test invalid token.", guestName = "Guest User", guestEmail = "invalid-token@example.com" });
        using var doc = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var reference = doc.RootElement.GetProperty("reference").GetString()!;
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/public/complaints/{reference}/guest");
        request.Headers.Add("X-Guest-Access-Token", "not-a-valid-secret");
        Assert.Equal(HttpStatusCode.NotFound, (await Client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Guest_Can_Revoke_Access_And_Revoked_Token_Stops_Working()
    {
        using (var enable = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            enable.Content = JsonContent.Create(new { allowRegisteredSubmissions = true, allowGuestSubmissions = true });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(enable)).StatusCode);
        }
        var created = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { subject = "Revocation test", description = "Revoke access.", guestName = "Guest User", guestEmail = "revoke@example.com" });
        using var doc = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var reference = doc.RootElement.GetProperty("reference").GetString()!;
        var token = doc.RootElement.GetProperty("guestAccessToken").GetString()!;
        using var revoke = new HttpRequestMessage(HttpMethod.Post, $"/api/public/complaints/{reference}/guest/revoke");
        revoke.Headers.Add("X-Guest-Access-Token", token);
        Assert.Equal(HttpStatusCode.NoContent, (await Client.SendAsync(revoke)).StatusCode);
        using var track = new HttpRequestMessage(HttpMethod.Get, $"/api/public/complaints/{reference}/guest");
        track.Headers.Add("X-Guest-Access-Token", token);
        Assert.Equal(HttpStatusCode.NotFound, (await Client.SendAsync(track)).StatusCode);
    }


    [Fact]
    public async Task Expired_Guest_Token_Cannot_Track_Complaint()
    {
        using (var enable = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            enable.Content = JsonContent.Create(new { allowRegisteredSubmissions = true, allowGuestSubmissions = true });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(enable)).StatusCode);
        }
        var created = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { subject = "Expired access", description = "Expiry check.", guestName = "Guest User", guestEmail = "expired@example.com" });
        using var doc = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var reference = doc.RootElement.GetProperty("reference").GetString()!;
        var token = doc.RootElement.GetProperty("guestAccessToken").GetString()!;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var access = await db.ComplaintGuestAccesses.SingleAsync(a => a.Complaint.PublicReference == reference);
            access.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/public/complaints/{reference}/guest");
        request.Headers.Add("X-Guest-Access-Token", token);
        Assert.Equal(HttpStatusCode.NotFound, (await Client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Registered_Account_Can_Submit_Through_Public_Portal_Without_Membership()
    {
        using var request = AuthorizedRequest(HttpMethod.Post, $"/api/public/organizations/{_organizationBSlug}/complaints");
        request.Content = JsonContent.Create(new { subject = "Registered portal issue", description = "Submitted by an authenticated account." });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var reference = document.RootElement.GetProperty("reference").GetString();
        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var stored = await verifyDb.Complaints.SingleAsync(c => c.PublicReference == reference);
        Assert.Equal(_userId, stored.SubmittedByUserId);
        Assert.Equal(_organizationBId, stored.OrganizationId);
        Assert.Null(stored.GuestEmail);
    }

    [Fact]
    public async Task Disabling_Registered_Submissions_Blocks_Public_And_Member_Intake()
    {
        using (var update = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            update.Content = JsonContent.Create(new { allowRegisteredSubmissions = false, allowGuestSubmissions = true });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(update)).StatusCode);
        }

        using (var publicRequest = AuthorizedRequest(HttpMethod.Post, $"/api/public/organizations/{_organizationASlug}/complaints"))
        {
            publicRequest.Content = JsonContent.Create(new { subject = "Blocked", description = "Should not be accepted." });
            Assert.Equal(HttpStatusCode.Forbidden, (await Client.SendAsync(publicRequest)).StatusCode);
        }
        using (var memberRequest = AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationAId}/complaints"))
        {
            memberRequest.Content = JsonContent.Create(new { subject = "Blocked member", description = "Should not be accepted." });
            Assert.Equal(HttpStatusCode.Forbidden, (await Client.SendAsync(memberRequest)).StatusCode);
        }
    }

    [Fact]
    public async Task Public_Intake_Does_Not_Accept_Complaints_For_Inactive_Organizations()
    {
        using (var update = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            update.Content = JsonContent.Create(new { allowRegisteredSubmissions = true, allowGuestSubmissions = true });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(update)).StatusCode);
        }
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            (await db.Organizations.SingleAsync(o => o.Id == _organizationAId)).IsActive = false;
            await db.SaveChangesAsync();
        }
        var response = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { subject = "Inactive tenant", description = "Must not be accepted.", guestName = "Guest", guestEmail = "guest@example.com" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Member_Can_List_Complaints_In_Their_Organization()
    {
        using var request = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationAId}/complaints");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Tenant A complaint", body);
        Assert.DoesNotContain("Tenant B complaint", body);
    }

    [Fact]
    public async Task Owner_Can_Assign_And_Unassign_Complaint_With_AppendOnly_History()
    {
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        using (var assign = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/assignment"))
        {
            assign.Content = JsonContent.Create(new { assignedToUserId = handler.UserId, reason = "Initial triage" });
            var response = await Client.SendAsync(assign);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var unassign = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/assignment"))
        {
            unassign.Content = JsonContent.Create(new { assignedToUserId = (int?)null, reason = "Requeue" });
            var response = await Client.SendAsync(unassign);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.Null((await db.Complaints.SingleAsync(c => c.Id == _complaintAId)).AssignedToUserId);
        var history = await db.ComplaintAssignmentHistory.Where(h => h.ComplaintId == _complaintAId)
            .OrderBy(h => h.OccurredAt).ToListAsync();
        Assert.Equal(2, history.Count);
        Assert.Null(history[0].PreviousAssigneeUserId);
        Assert.Equal(handler.UserId, history[0].AssignedToUserId);
        Assert.Equal(handler.UserId, history[1].PreviousAssigneeUserId);
        Assert.Null(history[1].AssignedToUserId);
        Assert.All(history, h => Assert.Equal(_userId, h.AssignedByUserId));
    }

    [Fact]
    public async Task Owner_Can_Change_Priority_And_History_Is_Recorded()
    {
        using (var request = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/priority"))
        {
            request.Content = JsonContent.Create(new { priority = "urgent", reason = "Service outage" });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(request)).StatusCode);
        }

        using (var historyRequest = AuthorizedRequest(HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/priority-history"))
        {
            var response = await Client.SendAsync(historyRequest);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.Contains("Normal", body);
            Assert.Contains("Urgent", body);
            Assert.Contains("Service outage", body);
        }

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.Equal("Urgent", (await db.Complaints.SingleAsync(c => c.Id == _complaintAId)).Priority);
        Assert.Single(await db.ComplaintPriorityHistory.Where(h => h.ComplaintId == _complaintAId).ToListAsync());
    }

    [Fact]
    public async Task Invalid_Complaint_Priority_Is_Rejected()
    {
        using var request = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/priority");
        request.Content = JsonContent.Create(new { priority = "Emergency" });
        Assert.Equal(HttpStatusCode.BadRequest, (await Client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Workflow_Controls_Resolve_Close_And_Reopen_With_Auditable_History()
    {
        var complainant = await CreateMemberAsync(
            "Complainant", _organizationAId);

        int activeStateId;
        int resolvedStateId;
        int closedStateId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var workflow = new WorkflowDefinition { OrganizationId = _organizationAId, Name = "Lifecycle test", IsActive = true };
            db.WorkflowDefinitions.Add(workflow);
            await db.SaveChangesAsync();
            var active = new WorkflowState { WorkflowDefinitionId = workflow.Id, Name = "In Progress", Code = "IN_PROGRESS", IsInitial = true, LifecycleStage = "Active" };
            var resolved = new WorkflowState { WorkflowDefinitionId = workflow.Id, Name = "Solution Provided", Code = "SOLUTION_PROVIDED", LifecycleStage = "Resolved" };
            var closed = new WorkflowState { WorkflowDefinitionId = workflow.Id, Name = "Archived", Code = "ARCHIVED", IsFinal = true, LifecycleStage = "Closed" };
            db.WorkflowStates.AddRange(active, resolved, closed);
            await db.SaveChangesAsync();
            db.WorkflowTransitions.AddRange(
                new WorkflowTransition { WorkflowDefinitionId = workflow.Id, FromStateId = active.Id, ToStateId = resolved.Id, Name = "Resolve" },
                new WorkflowTransition { WorkflowDefinitionId = workflow.Id, FromStateId = resolved.Id, ToStateId = closed.Id, Name = "Close" },
                new WorkflowTransition { WorkflowDefinitionId = workflow.Id, FromStateId = resolved.Id, ToStateId = active.Id, Name = "Reopen" },
                new WorkflowTransition { WorkflowDefinitionId = workflow.Id, FromStateId = closed.Id, ToStateId = active.Id, Name = "Reopen closed" });
            var complaint = await db.Complaints.SingleAsync(c => c.Id == _complaintAId);
            complaint.WorkflowStateId = active.Id;
            complaint.Status = active.Name;
            complaint.SubmittedByUserId = complainant.UserId;
            await db.SaveChangesAsync();
            activeStateId = active.Id;
            resolvedStateId = resolved.Id;
            closedStateId = closed.Id;
        }

        using (var missingSummary = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/status"))
        {
            missingSummary.Content = JsonContent.Create(new { status = "SOLUTION_PROVIDED" });
            Assert.Equal(HttpStatusCode.BadRequest, (await Client.SendAsync(missingSummary)).StatusCode);
        }

        using (var resolve = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/status"))
        {
            resolve.Content = JsonContent.Create(new { status = "SOLUTION_PROVIDED", resolutionSummary = "Replaced the failed component." });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(resolve)).StatusCode);
        }
        using (var close = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/status"))
        {
            close.Content = JsonContent.Create(new { status = "ARCHIVED" });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(close)).StatusCode);
        }
        using (var missingReason = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/status"))
        {
            missingReason.Content = JsonContent.Create(new { status = "IN_PROGRESS" });
            Assert.Equal(HttpStatusCode.BadRequest, (await Client.SendAsync(missingReason)).StatusCode);
        }
        using (var reopen = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/status"))
        {
            reopen.Content = JsonContent.Create(new { status = "IN_PROGRESS", reason = "The reported issue returned." });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(reopen)).StatusCode);
        }

        using (var historyRequest = AuthorizedRequest(HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/lifecycle-history"))
        {
            var historyResponse = await Client.SendAsync(historyRequest);
            Assert.Equal(HttpStatusCode.OK, historyResponse.StatusCode);
            var historyBody = await historyResponse.Content.ReadAsStringAsync();
            Assert.Contains("Resolved", historyBody);
            Assert.Contains("Closed", historyBody);
            Assert.Contains("Reopened", historyBody);
        }

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var updated = await verifyDb.Complaints.SingleAsync(c => c.Id == _complaintAId);
        Assert.Equal(activeStateId, updated.WorkflowStateId);
        Assert.Null(updated.ResolvedAt);
        Assert.Null(updated.ClosedAt);
        Assert.Null(updated.ResolutionSummary);
        Assert.NotNull(updated.LastReopenedAt);
        var history = await verifyDb.ComplaintLifecycleHistory.Where(h => h.ComplaintId == _complaintAId).OrderBy(h => h.OccurredAt).ThenBy(h => h.Id).ToListAsync();
        Assert.Equal(new[] { "Resolved", "Closed", "Reopened" }, history.Select(h => h.EventType));
        Assert.Equal(resolvedStateId, history[0].ToWorkflowStateId);
        Assert.Equal(closedStateId, history[1].ToWorkflowStateId);
        Assert.Equal("The reported issue returned.", history[2].Reason);

        // BE-11 workflow notification assertions.
        var notifications = await verifyDb.NotificationOutboxMessages
            .AsNoTracking()
            .Where(n =>
                n.OrganizationId == _organizationAId &&
                n.ComplaintId == _complaintAId &&
                n.EventType == "ComplaintStatusChanged")
            .ToListAsync();

        Assert.Equal(3, notifications.Count);

        Assert.All(notifications, n =>
        {
            Assert.Equal(complainant.UserId, n.RecipientUserId);
            Assert.NotEqual(_userId, n.RecipientUserId);
            Assert.Equal(0, n.AttemptCount);
            Assert.Null(n.SentAt);
            Assert.Null(n.FailedAt);
        });

        Assert.Equal(
            3,
            notifications.Select(n => n.DeduplicationKey)
                .Distinct()
                .Count());

        foreach (var transition in history)
        {
            Assert.Contains(notifications, n =>
                n.DeduplicationKey ==
                $"lifecycle:{transition.Id}:user:{complainant.UserId}");
        }

        // Every workflow email notification must have a matching
        // in-app notification for the original complainant.
        var inAppNotifications = await verifyDb.InAppNotifications
            .AsNoTracking()
            .Where(n =>
                n.OrganizationId == _organizationAId &&
                n.ComplaintId == _complaintAId &&
                n.EventType == "ComplaintStatusChanged")
            .ToListAsync();

        Assert.Equal(3, inAppNotifications.Count);

        Assert.All(inAppNotifications, n =>
        {
            Assert.Equal(complainant.UserId, n.RecipientUserId);
            Assert.Null(n.ReadAt);
        });

        Assert.Equal(
            notifications.Select(n => n.DeduplicationKey)
                .OrderBy(key => key)
                .ToArray(),
            inAppNotifications.Select(n => n.DeduplicationKey)
                .OrderBy(key => key)
                .ToArray());

        foreach (var transition in history)
        {
            Assert.Contains(inAppNotifications, n =>
                n.DeduplicationKey ==
                $"lifecycle:{transition.Id}:user:{complainant.UserId}");
        }
    }

    [Fact]
    public async Task ComplaintHandler_Can_View_Only_Complaints_Assigned_To_Them()
    {
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var otherHandler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        int unassignedId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var assigned = await db.Complaints.SingleAsync(c => c.Id == _complaintAId);
            assigned.AssignedToUserId = handler.UserId;
            var other = new Complaint
            {
                OrganizationId = _organizationAId, Subject = "Other handler complaint",
                Description = "Not visible to this handler", Status = "Submitted",
                AssignedToUserId = otherHandler.UserId, SubmittedAt = DateTime.UtcNow
            };
            var unassigned = new Complaint
            {
                OrganizationId = _organizationAId, Subject = "Unassigned complaint",
                Description = "Not visible to handlers", Status = "Submitted", SubmittedAt = DateTime.UtcNow
            };
            db.Complaints.AddRange(other, unassigned);
            await db.SaveChangesAsync();
            unassignedId = unassigned.Id;
        }

        using (var list = AuthorizedRequestAs(handler.UserId, HttpMethod.Get, $"/api/organizations/{_organizationAId}/complaints"))
        {
            var response = await Client.SendAsync(list);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            Assert.Contains("Tenant A complaint", body);
            Assert.DoesNotContain("Other handler complaint", body);
            Assert.DoesNotContain("Unassigned complaint", body);
        }

        using (var assignedDetail = AuthorizedRequestAs(handler.UserId, HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}"))
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(assignedDetail)).StatusCode);

        using var unassignedDetail = AuthorizedRequestAs(handler.UserId, HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{unassignedId}");
        Assert.Equal(HttpStatusCode.NotFound, (await Client.SendAsync(unassignedDetail)).StatusCode);
    }

    [Fact]
    public async Task ComplaintHandler_Cannot_Transition_A_Complaint_Assigned_To_Someone_Else()
    {
        var actor = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var assignee = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            (await db.Complaints.SingleAsync(c => c.Id == _complaintAId)).AssignedToUserId = assignee.UserId;
            await db.SaveChangesAsync();
        }
        using var request = AuthorizedRequestAs(actor.UserId, HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/status");
        request.Content = JsonContent.Create(new { status = "Resolved" });
        Assert.Equal(HttpStatusCode.NotFound, (await Client.SendAsync(request)).StatusCode);

        using var priorityRequest = AuthorizedRequestAs(actor.UserId, HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/priority");
        priorityRequest.Content = JsonContent.Create(new { priority = "High" });
        Assert.Equal(HttpStatusCode.NotFound, (await Client.SendAsync(priorityRequest)).StatusCode);
    }

    [Fact]
    public async Task ComplaintHandler_Cannot_Assign_Complaints()
    {
        var target = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            (await db.OrganizationMemberships.SingleAsync(m => m.OrganizationId == _organizationAId && m.UserId == _userId)).Role = "ComplaintHandler";
            await db.SaveChangesAsync();
        }
        using var request = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/assignment");
        request.Content = JsonContent.Create(new { assignedToUserId = target.UserId });
        Assert.Equal(HttpStatusCode.Forbidden, (await Client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Complaint_Cannot_Be_Assigned_To_Ineligible_Or_CrossTenant_Member()
    {
        var complainant = await CreateMemberAsync("Complainant", _organizationAId);
        var foreignHandler = await CreateMemberAsync("ComplaintHandler", _organizationBId);
        foreach (var targetUserId in new[] { complainant.UserId, foreignHandler.UserId })
        {
            using var request = AuthorizedRequest(HttpMethod.Patch,
                $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/assignment");
            request.Content = JsonContent.Create(new { assignedToUserId = targetUserId });
            Assert.Equal(HttpStatusCode.BadRequest, (await Client.SendAsync(request)).StatusCode);
        }
    }

    [Fact]
    public async Task NonMember_Cannot_List_Another_Organizations_Complaints()
    {
        using var request = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationBId}/complaints");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Member_Cannot_Read_Another_Tenants_Complaint_By_Changing_Complaint_Id()
    {
        using var request = AuthorizedRequest(HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintBId}");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task NonMember_Cannot_Create_Complaint_In_Another_Organization()
    {
        using var request = AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationBId}/complaints");
        request.Content = JsonContent.Create(new { subject = "Unauthorized complaint", description = "This must not be stored in tenant B." });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.False(await db.Complaints.AnyAsync(c => c.OrganizationId == _organizationBId && c.Subject == "Unauthorized complaint"));
    }

    [Fact]
    public async Task Member_Cannot_Update_Another_Tenants_Complaint()
    {
        using var request = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintBId}/status");
        request.Content = JsonContent.Create(new { status = "Resolved" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var otherTenantComplaint = await db.Complaints.SingleAsync(c => c.Id == _complaintBId);
        Assert.Equal("Submitted", otherTenantComplaint.Status);
    }

    [Fact]
    public async Task Basic_Member_Cannot_Change_Complaint_Status()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var membership = await db.OrganizationMemberships.SingleAsync(m => m.OrganizationId == _organizationAId && m.UserId == _userId);
            membership.Role = "Member";
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/status");
        request.Content = JsonContent.Create(new { status = "Resolved" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Inactive_Membership_Cannot_Access_Organization()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var membership = await db.OrganizationMemberships.SingleAsync(m => m.OrganizationId == _organizationAId && m.UserId == _userId);
            membership.IsActive = false;
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationAId}/complaints");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Inactive_Organization_Cannot_Be_Accessed()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var organization = await db.Organizations.SingleAsync(o => o.Id == _organizationAId);
            organization.IsActive = false;
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationAId}/complaints");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Deactivated_User_Cannot_Use_An_Old_Access_Token()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == _userId);
            user.IsActive = false;
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationAId}/complaints");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Anonymous_User_Cannot_List_Complaints()
    {
        var response = await Client.GetAsync($"/api/organizations/{_organizationAId}/complaints");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Member_Can_List_Only_Their_Active_Organizations()
    {
        using var request = AuthorizedRequest(HttpMethod.Get, "/api/organizations");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var organizations = document.RootElement.EnumerateArray().ToArray();
        Assert.Single(organizations);
        Assert.Equal(_organizationAId, organizations[0].GetProperty("id").GetInt32());
        Assert.Equal("Owner", organizations[0].GetProperty("role").GetString());
    }

    [Fact]
    public async Task Member_Can_Get_Organization_Details()
    {
        using var request = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationAId}");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(_organizationAId, document.RootElement.GetProperty("id").GetInt32());
        Assert.Equal("Tenant A", document.RootElement.GetProperty("name").GetString());
        Assert.Equal("Owner", document.RootElement.GetProperty("role").GetString());
    }

    [Fact]
    public async Task NonMember_Cannot_Get_Another_Organizations_Details()
    {
        using var request = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationBId}");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Inactive_Membership_Is_Excluded_From_Organization_List()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var membership = await db.OrganizationMemberships.SingleAsync(m =>
                m.OrganizationId == _organizationAId && m.UserId == _userId);
            membership.IsActive = false;
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(HttpMethod.Get, "/api/organizations");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Empty(document.RootElement.EnumerateArray());
    }

    [Fact]
    public async Task Deactivated_User_Cannot_List_Organizations()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == _userId);
            user.IsActive = false;
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(HttpMethod.Get, "/api/organizations");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Authenticated_User_Can_Create_Organization_And_Becomes_Owner()
    {
        using var request = AuthorizedRequest(HttpMethod.Post, "/api/organizations");
        request.Content = JsonContent.Create(new { name = "New Organization", slug = "New-Organization" });

        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var organizationId = document.RootElement.GetProperty("id").GetInt32();
        Assert.Equal("New Organization", document.RootElement.GetProperty("name").GetString());
        Assert.Equal("new-organization", document.RootElement.GetProperty("slug").GetString());
        Assert.Equal("Owner", document.RootElement.GetProperty("role").GetString());

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var organization = await db.Organizations.SingleAsync(o => o.Id == organizationId);
        var membership = await db.OrganizationMemberships.SingleAsync(m =>
            m.OrganizationId == organizationId && m.UserId == _userId);
        Assert.Equal("new-organization", organization.Slug);
        Assert.Equal("Owner", membership.Role);
        Assert.True(membership.IsActive);
    }

    [Fact]
    public async Task User_Can_Create_Multiple_Organizations_With_Ownership_In_Each()
    {
        foreach (var slug in new[] { "second-organization", "third-organization" })
        {
            using var request = AuthorizedRequest(HttpMethod.Post, "/api/organizations");
            request.Content = JsonContent.Create(new { name = $"Organization {slug}", slug });
            var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var ownedOrganizations = await db.OrganizationMemberships
            .Where(m => m.UserId == _userId && m.Role == "Owner")
            .CountAsync();
        Assert.Equal(3, ownedOrganizations); // Tenant A plus the two created above.
    }

    [Fact]
    public async Task Duplicate_Organization_Slug_Returns_Conflict()
    {
        using (var first = AuthorizedRequest(HttpMethod.Post, "/api/organizations"))
        {
            first.Content = JsonContent.Create(new { name = "First Organization", slug = "shared-slug" });
            var firstResponse = await Client.SendAsync(first);
            Assert.Equal(HttpStatusCode.Created, firstResponse.StatusCode);
        }

        using var second = AuthorizedRequest(HttpMethod.Post, "/api/organizations");
        second.Content = JsonContent.Create(new { name = "Second Organization", slug = "SHARED-SLUG" });
        var secondResponse = await Client.SendAsync(second);
        Assert.Equal(HttpStatusCode.Conflict, secondResponse.StatusCode);
    }

    [Fact]
    public async Task Invalid_Organization_Slug_Is_Rejected()
    {
        using var request = AuthorizedRequest(HttpMethod.Post, "/api/organizations");
        request.Content = JsonContent.Create(new { name = "Invalid Slug Org", slug = "not a valid slug!" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Anonymous_User_Cannot_Create_Organization()
    {
        var response = await Client.PostAsJsonAsync("/api/organizations",
            new { name = "Anonymous Organization", slug = "anonymous-organization" });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Deactivated_User_Cannot_Create_Organization()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == _userId);
            user.IsActive = false;
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(HttpMethod.Post, "/api/organizations");
        request.Content = JsonContent.Create(new { name = "Blocked Organization", slug = "blocked-organization" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.False(await verifyDb.Organizations.AnyAsync(o => o.Slug == "blocked-organization"));
    }


    [Fact]
    public async Task Owner_Can_Create_Invitation_And_Only_Token_Hash_Is_Persisted()
    {
        const string invitedEmail = "new-member@example.invalid";
        using var request = AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationAId}/invitations");
        request.Content = JsonContent.Create(new { email = invitedEmail, role = "ComplaintHandler" });

        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Contains(invitedEmail, _emailService.LastRecipient);
        var token = ExtractInvitationToken(_emailService.LastHtmlBody);
        Assert.Equal(32, Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(token).Length);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var invitation = await db.OrganizationInvitations.SingleAsync(i => i.NormalizedEmail == invitedEmail.ToUpperInvariant());
        Assert.Equal(64, invitation.TokenHash.Length);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(token))), invitation.TokenHash);
        Assert.DoesNotContain(token, await response.Content.ReadAsStringAsync());
        Assert.False(await db.OrganizationMemberships.AnyAsync(m => m.OrganizationId == _organizationAId && m.UserId != _userId));
    }

    [Fact]
    public async Task ComplaintHandler_Cannot_Create_Organization_Invitation()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var membership = await db.OrganizationMemberships.SingleAsync(m => m.OrganizationId == _organizationAId && m.UserId == _userId);
            membership.Role = "ComplaintHandler";
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationAId}/invitations");
        request.Content = JsonContent.Create(new { email = "blocked@example.invalid", role = "Complainant" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_emailService.LastHtmlBody);
    }

    [Fact]
    public async Task OrganizationAdministrator_Can_Invite_ComplaintHandler()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var membership = await db.OrganizationMemberships.SingleAsync(m =>
                m.OrganizationId == _organizationAId && m.UserId == _userId);
            membership.Role = "OrganizationAdministrator";
            await db.SaveChangesAsync();
        }

        const string invitedEmail = "admin-handler@example.invalid";
        using var request = AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationAId}/invitations");
        request.Content = JsonContent.Create(new { email = invitedEmail, role = "ComplaintHandler" });
        var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(invitedEmail, _emailService.LastRecipient);
        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.True(await verifyDb.OrganizationInvitations.AnyAsync(i =>
            i.OrganizationId == _organizationAId && i.NormalizedEmail == invitedEmail.ToUpperInvariant() &&
            i.Role == "ComplaintHandler"));
    }

    [Fact]
    public async Task OrganizationAdministrator_Cannot_Invite_Another_Administrator()
    {
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var membership = await db.OrganizationMemberships.SingleAsync(m =>
                m.OrganizationId == _organizationAId && m.UserId == _userId);
            membership.Role = "OrganizationAdministrator";
            await db.SaveChangesAsync();
        }

        const string invitedEmail = "admin-escalation@example.invalid";
        using var request = AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationAId}/invitations");
        request.Content = JsonContent.Create(new { email = invitedEmail, role = "OrganizationAdministrator" });
        var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_emailService.LastHtmlBody);
        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.False(await verifyDb.OrganizationInvitations.AnyAsync(i =>
            i.OrganizationId == _organizationAId && i.NormalizedEmail == invitedEmail.ToUpperInvariant()));
    }

    [Fact]
    public async Task Owner_Can_Invite_OrganizationAdministrator()
    {
        const string invitedEmail = "owner-appointed-admin@example.invalid";
        using var request = AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationAId}/invitations");
        request.Content = JsonContent.Create(new { email = invitedEmail, role = "OrganizationAdministrator" });
        var response = await Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(invitedEmail, _emailService.LastRecipient);
        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.True(await verifyDb.OrganizationInvitations.AnyAsync(i =>
            i.OrganizationId == _organizationAId && i.NormalizedEmail == invitedEmail.ToUpperInvariant() &&
            i.Role == "OrganizationAdministrator"));
    }

    [Fact]
    public async Task Ordinary_Invitation_Cannot_Grant_Owner_Role()
    {
        using var request = AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationAId}/invitations");
        request.Content = JsonContent.Create(new { email = "owner-target@example.invalid", role = "Owner" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Invitation_Cannot_Be_Accepted_By_An_Unmatched_Email()
    {
        const string invitedEmail = "intended@example.invalid";
        var token = await CreateInvitationAsync(invitedEmail);
        var otherUserId = await CreateConfirmedUserAsync("different@example.invalid");

        using var request = AuthorizedRequestAs(otherUserId, HttpMethod.Post, "/api/organizations/invitations/accept");
        request.Content = JsonContent.Create(new { token });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.False(await db.OrganizationMemberships.AnyAsync(m => m.OrganizationId == _organizationAId && m.UserId == otherUserId));
        Assert.True(await db.OrganizationInvitations.AnyAsync(i => i.NormalizedEmail == invitedEmail.ToUpperInvariant() && i.AcceptedAt == null));
    }

    [Fact]
    public async Task Verified_Invited_User_Can_Accept_Invitation_Exactly_Once()
    {
        const string invitedEmail = "accept-me@example.invalid";
        var token = await CreateInvitationAsync(invitedEmail);
        var invitedUserId = await CreateConfirmedUserAsync(invitedEmail);

        using var request = AuthorizedRequestAs(invitedUserId, HttpMethod.Post, "/api/organizations/invitations/accept");
        request.Content = JsonContent.Create(new { token });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var replay = AuthorizedRequestAs(invitedUserId, HttpMethod.Post, "/api/organizations/invitations/accept");
        replay.Content = JsonContent.Create(new { token });
        var replayResponse = await Client.SendAsync(replay);
        Assert.Equal(HttpStatusCode.BadRequest, replayResponse.StatusCode);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var membership = await db.OrganizationMemberships.SingleAsync(m => m.OrganizationId == _organizationAId && m.UserId == invitedUserId);
        Assert.True(membership.IsActive);
        Assert.Equal("ComplaintHandler", membership.Role);
        Assert.Equal(1, await db.OrganizationMemberships.CountAsync(m => m.OrganizationId == _organizationAId && m.UserId == invitedUserId));
        Assert.NotNull(await db.OrganizationInvitations.SingleAsync(i => i.TokenHash == Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(token))) && i.AcceptedAt != null));
    }

    [Fact]
    public async Task Revoked_Invitation_Cannot_Be_Accepted()
    {
        const string invitedEmail = "revoked@example.invalid";
        var token = await CreateInvitationAsync(invitedEmail);
        var invitedUserId = await CreateConfirmedUserAsync(invitedEmail);
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var invitation = await db.OrganizationInvitations.SingleAsync(i => i.NormalizedEmail == invitedEmail.ToUpperInvariant());

        using var revoke = AuthorizedRequest(HttpMethod.Delete, $"/api/organizations/{_organizationAId}/invitations/{invitation.Id}");
        var revokeResponse = await Client.SendAsync(revoke);
        Assert.Equal(HttpStatusCode.NoContent, revokeResponse.StatusCode);

        using var accept = AuthorizedRequestAs(invitedUserId, HttpMethod.Post, "/api/organizations/invitations/accept");
        accept.Content = JsonContent.Create(new { token });
        var acceptResponse = await Client.SendAsync(accept);
        Assert.Equal(HttpStatusCode.BadRequest, acceptResponse.StatusCode);
        Assert.False(await db.OrganizationMemberships.AnyAsync(m => m.OrganizationId == _organizationAId && m.UserId == invitedUserId));
    }


    [Fact]
    public async Task Expired_Invitation_Cannot_Be_Accepted()
    {
        const string invitedEmail = "expired@example.invalid";
        var token = await CreateInvitationAsync(invitedEmail);
        var invitedUserId = await CreateConfirmedUserAsync(invitedEmail);
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var invitation = await db.OrganizationInvitations.SingleAsync(i => i.NormalizedEmail == invitedEmail.ToUpperInvariant());
            invitation.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }

        using var accept = AuthorizedRequestAs(invitedUserId, HttpMethod.Post, "/api/organizations/invitations/accept");
        accept.Content = JsonContent.Create(new { token });
        var response = await Client.SendAsync(accept);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.False(await verifyDb.OrganizationMemberships.AnyAsync(m => m.OrganizationId == _organizationAId && m.UserId == invitedUserId));
    }

    [Fact]
    public async Task Unverified_User_Cannot_Accept_Invitation()
    {
        const string invitedEmail = "unverified@example.invalid";
        var token = await CreateInvitationAsync(invitedEmail);
        var invitedUserId = await CreateConfirmedUserAsync(invitedEmail);
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var invitedUser = await db.Users.SingleAsync(u => u.Id == invitedUserId);
            invitedUser.EmailConfirmed = false;
            await db.SaveChangesAsync();
        }

        using var accept = AuthorizedRequestAs(invitedUserId, HttpMethod.Post, "/api/organizations/invitations/accept");
        accept.Content = JsonContent.Create(new { token });
        var response = await Client.SendAsync(accept);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Duplicate_Pending_Invitation_Is_Rejected()
    {
        const string invitedEmail = "duplicate@example.invalid";
        _ = await CreateInvitationAsync(invitedEmail);
        using var request = AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationAId}/invitations");
        request.Content = JsonContent.Create(new { email = invitedEmail, role = "Complainant" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Concurrent_Acceptance_Consumes_Invitation_Only_Once()
    {
        const string invitedEmail = "race@example.invalid";
        var token = await CreateInvitationAsync(invitedEmail);
        var invitedUserId = await CreateConfirmedUserAsync(invitedEmail);

        using var first = AuthorizedRequestAs(invitedUserId, HttpMethod.Post, "/api/organizations/invitations/accept");
        first.Content = JsonContent.Create(new { token });
        using var second = AuthorizedRequestAs(invitedUserId, HttpMethod.Post, "/api/organizations/invitations/accept");
        second.Content = JsonContent.Create(new { token });
        var responses = await Task.WhenAll(Client.SendAsync(first), Client.SendAsync(second));
        Assert.Single(responses.Where(r => r.StatusCode == HttpStatusCode.OK));
        var responseDetails = new List<string>();
        foreach (var response in responses)
        {
            var body = await response.Content.ReadAsStringAsync();
            responseDetails.Add($"{(int)response.StatusCode} {response.StatusCode}: {body}");
        }
        Assert.All(responses, r => Assert.True(
            new[] { HttpStatusCode.OK, HttpStatusCode.BadRequest, HttpStatusCode.Conflict }.Contains(r.StatusCode),
            "Unexpected concurrent acceptance response(s): " + string.Join(" | ", responseDetails)));

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.Equal(1, await db.OrganizationMemberships.CountAsync(m => m.OrganizationId == _organizationAId && m.UserId == invitedUserId));
    }

    [Fact]
    public async Task Owner_Can_List_Organization_Members_Without_Leaking_Other_Tenants()
    {
        _ = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        _ = await CreateMemberAsync("Complainant", _organizationBId);

        using var request = AuthorizedRequest(HttpMethod.Get, $"/api/organizations/{_organizationAId}/members");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var members = document.RootElement.EnumerateArray().ToArray();
        Assert.Equal(2, members.Length);
        Assert.Contains(members, m => m.GetProperty("role").GetString() == "Owner");
        Assert.DoesNotContain(members, m => m.GetProperty("role").GetString() == "Complainant");
    }

    [Fact]
    public async Task Owner_Can_Change_Member_Role_And_Audit_The_Change()
    {
        var member = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        using var request = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/members/{member.MembershipId}/role");
        request.Content = JsonContent.Create(new { role = "Complainant" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var membership = await db.OrganizationMemberships.SingleAsync(m => m.Id == member.MembershipId);
        Assert.Equal("Complainant", membership.Role);
        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a =>
            a.OrganizationId == _organizationAId && a.TargetUserId == member.UserId &&
            a.EventType == "MembershipRoleChanged"));
    }

    [Fact]
    public async Task Administrator_Cannot_Grant_Administrator_Role()
    {
        var member = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var actorMembership = await db.OrganizationMemberships.SingleAsync(m =>
                m.OrganizationId == _organizationAId && m.UserId == _userId);
            actorMembership.Role = "OrganizationAdministrator";
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/members/{member.MembershipId}/role");
        request.Content = JsonContent.Create(new { role = "OrganizationAdministrator" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.Equal("ComplaintHandler", (await verifyDb.OrganizationMemberships.SingleAsync(m => m.Id == member.MembershipId)).Role);
    }

    [Fact]
    public async Task Owner_Can_Deactivate_And_Reactivate_Membership()
    {
        var member = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        using (var deactivate = AuthorizedRequest(HttpMethod.Delete,
            $"/api/organizations/{_organizationAId}/members/{member.MembershipId}"))
        {
            var response = await Client.SendAsync(deactivate);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        using (var memberRequest = AuthorizedRequestAs(member.UserId, HttpMethod.Get,
            $"/api/organizations/{_organizationAId}"))
        {
            var response = await Client.SendAsync(memberRequest);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        using (var reactivate = AuthorizedRequest(HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/members/{member.MembershipId}/reactivate"))
        {
            var response = await Client.SendAsync(reactivate);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        using var restoredRequest = AuthorizedRequestAs(member.UserId, HttpMethod.Get,
            $"/api/organizations/{_organizationAId}");
        var restoredResponse = await Client.SendAsync(restoredRequest);
        Assert.Equal(HttpStatusCode.OK, restoredResponse.StatusCode);
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a => a.TargetUserId == member.UserId && a.EventType == "MembershipDeactivated"));
        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a => a.TargetUserId == member.UserId && a.EventType == "MembershipReactivated"));
    }

    [Fact]
    public async Task Owner_Cannot_Deactivate_Another_Owner_Through_Membership_Endpoint()
    {
        var secondOwner = await CreateMemberAsync("Owner", _organizationAId);
        using var request = AuthorizedRequest(HttpMethod.Delete,
            $"/api/organizations/{_organizationAId}/members/{secondOwner.MembershipId}");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Owner_Cannot_Deactivate_Their_Own_Final_Owner_Membership()
    {
        using var request = AuthorizedRequest(HttpMethod.Delete,
            $"/api/organizations/{_organizationAId}/members/{await GetOwnMembershipIdAsync()}");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.True(await db.OrganizationMemberships.AnyAsync(m =>
            m.OrganizationId == _organizationAId && m.UserId == _userId && m.IsActive && m.Role == "Owner"));
    }

    [Fact]
    public async Task Owner_Cannot_Demote_Their_Own_Role_Through_Role_Endpoint()
    {
        var ownMembershipId = await GetOwnMembershipIdAsync();
        using var request = AuthorizedRequest(HttpMethod.Patch,
            $"/api/organizations/{_organizationAId}/members/{ownMembershipId}/role");
        request.Content = JsonContent.Create(new { role = "OrganizationAdministrator" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.Equal("Owner", (await db.OrganizationMemberships.SingleAsync(m => m.Id == ownMembershipId)).Role);
    }

    private async Task<int> GetOwnMembershipIdAsync()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        return await db.OrganizationMemberships.Where(m =>
            m.OrganizationId == _organizationAId && m.UserId == _userId).Select(m => m.Id).SingleAsync();
    }

    [Fact]
    public async Task Owner_Can_Transfer_Ownership_Atomically()
    {
        var successor = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        using var request = AuthorizedRequest(HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/ownership/transfer");
        request.Content = JsonContent.Create(new { targetMembershipId = successor.MembershipId });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var previousOwner = await db.OrganizationMemberships.SingleAsync(m => m.OrganizationId == _organizationAId && m.UserId == _userId);
        var newOwner = await db.OrganizationMemberships.SingleAsync(m => m.Id == successor.MembershipId);
        Assert.Equal("OrganizationAdministrator", previousOwner.Role);
        Assert.Equal("Owner", newOwner.Role);
        Assert.Equal(1, await db.OrganizationMemberships.CountAsync(m => m.OrganizationId == _organizationAId && m.IsActive && m.Role == "Owner"));
        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a => a.OrganizationId == _organizationAId &&
            a.EventType == "OrganizationOwnershipTransferred" && a.ActorUserId == _userId && a.TargetUserId == successor.UserId));
    }

    [Fact]
    public async Task Concurrent_Ownership_Transfers_Leave_Exactly_One_Active_Owner()
    {
        var firstCandidate = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        var secondCandidate = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var path = $"/api/organizations/{_organizationAId}/ownership/transfer";
        using var first = AuthorizedRequest(HttpMethod.Post, path);
        first.Content = JsonContent.Create(new { targetMembershipId = firstCandidate.MembershipId });
        using var second = AuthorizedRequest(HttpMethod.Post, path);
        second.Content = JsonContent.Create(new { targetMembershipId = secondCandidate.MembershipId });

        var outcomes = await Task.WhenAll(Client.SendAsync(first), Client.SendAsync(second));
        Assert.Single(outcomes, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(outcomes, response => response.StatusCode == HttpStatusCode.Forbidden);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var owners = await db.OrganizationMemberships.Where(m =>
            m.OrganizationId == _organizationAId && m.IsActive && m.Role == "Owner").ToListAsync();
        var owner = Assert.Single(owners);
        Assert.Contains(owner.UserId, new[] { firstCandidate.UserId, secondCandidate.UserId });
    }

    [Fact]
    public async Task Concurrent_Ownership_Transfer_And_Deactivation_Preserve_An_Active_Owner()
    {
        var successor = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var path = $"/api/organizations/{_organizationAId}";
        using var transfer = AuthorizedRequest(HttpMethod.Post, path + "/ownership/transfer");
        transfer.Content = JsonContent.Create(new { targetMembershipId = successor.MembershipId });
        using var deactivate = AuthorizedRequest(HttpMethod.Delete, path + $"/members/{successor.MembershipId}");

        var outcomes = await Task.WhenAll(Client.SendAsync(transfer), Client.SendAsync(deactivate));
        Assert.True(outcomes[0].StatusCode is HttpStatusCode.OK or HttpStatusCode.NotFound);
        Assert.True(outcomes[1].StatusCode is HttpStatusCode.NoContent or HttpStatusCode.Forbidden);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var owners = await db.OrganizationMemberships.Where(m =>
            m.OrganizationId == _organizationAId && m.IsActive && m.Role == "Owner").ToListAsync();
        Assert.Single(owners);
    }

    [Fact]
    public async Task Administrator_Cannot_Transfer_Ownership()
    {
        var successor = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var actorMembership = await db.OrganizationMemberships.SingleAsync(m =>
                m.OrganizationId == _organizationAId && m.UserId == _userId);
            actorMembership.Role = "OrganizationAdministrator";
            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/ownership/transfer");
        request.Content = JsonContent.Create(new { targetMembershipId = successor.MembershipId });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Membership_Management_Cannot_Target_Membership_From_Another_Organization()
    {
        var foreignMember = await CreateMemberAsync("ComplaintHandler", _organizationBId);
        using var request = AuthorizedRequest(HttpMethod.Delete,
            $"/api/organizations/{_organizationAId}/members/{foreignMember.MembershipId}");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Internal_Notes_Are_Visible_To_Staff_But_Never_To_Complainants()
    {
        using (var create = AuthorizedRequest(HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/messages"))
        {
            create.Content = JsonContent.Create(new { body = "Internal investigation detail", messageType = "InternalNote" });
            var response = await Client.SendAsync(create);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        using (var staffRead = AuthorizedRequest(HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/messages"))
        {
            var response = await Client.SendAsync(staffRead);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var json = await response.Content.ReadAsStringAsync();
            Assert.Contains("Internal investigation detail", json);
        }

        using (var complainantRead = AuthorizedRequest(HttpMethod.Get,
            "/api/public/complaints/" + (await GetComplaintReferenceAsync(_userId)) + "/messages"))
        {
            var response = await Client.SendAsync(complainantRead);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var json = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("Internal investigation detail", json);
        }
    }

    [Fact]
    public async Task Complainant_Can_Send_Public_Response_But_Cannot_Create_Internal_Note()
    {
        var reference = await GetComplaintReferenceAsync(_userId);
        using (var responseRequest = AuthorizedRequest(HttpMethod.Post, $"/api/public/complaints/{reference}/messages"))
        {
            responseRequest.Content = JsonContent.Create(new { body = "Here is the additional information." });
            var response = await Client.SendAsync(responseRequest);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        }

        using var forbiddenRequest = AuthorizedRequest(HttpMethod.Post, $"/api/public/complaints/{reference}/messages");
        forbiddenRequest.Content = JsonContent.Create(new { body = "Attempted private note", messageType = "InternalNote" });
        var forbidden = await Client.SendAsync(forbiddenRequest);
        Assert.Equal(HttpStatusCode.BadRequest, forbidden.StatusCode);
    }

    [Fact]
    public async Task Guest_Can_Exchange_Public_Messages_Without_Seeing_Internal_Notes()
    {
        using (var enable = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            enable.Content = JsonContent.Create(new { allowRegisteredSubmissions = true, allowGuestSubmissions = true });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(enable)).StatusCode);
        }
        var created = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { subject = "Guest communication", description = "Please investigate.", guestName = "Guest Person", guestEmail = "guest-message@example.com" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var document = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var reference = document.RootElement.GetProperty("reference").GetString()!;
        var token = document.RootElement.GetProperty("guestAccessToken").GetString()!;
        int guestComplaintId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            guestComplaintId = await db.Complaints.Where(c => c.PublicReference == reference).Select(c => c.Id).SingleAsync();
        }

        using (var staffReply = AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationAId}/complaints/{guestComplaintId}/messages"))
        {
            staffReply.Content = JsonContent.Create(new { body = "Public update for guest", messageType = "PublicReply" });
            Assert.Equal(HttpStatusCode.Created, (await Client.SendAsync(staffReply)).StatusCode);
        }
        using (var staffNote = AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationAId}/complaints/{guestComplaintId}/messages"))
        {
            staffNote.Content = JsonContent.Create(new { body = "Confidential staff note", messageType = "InternalNote" });
            Assert.Equal(HttpStatusCode.Created, (await Client.SendAsync(staffNote)).StatusCode);
        }

        using (var guestReply = new HttpRequestMessage(HttpMethod.Post, $"/api/public/complaints/{reference}/messages"))
        {
            guestReply.Headers.Add("X-Guest-Access-Token", token);
            guestReply.Content = JsonContent.Create(new { body = "Additional information from guest." });
            Assert.Equal(HttpStatusCode.Created, (await Client.SendAsync(guestReply)).StatusCode);
        }
        using var guestRead = new HttpRequestMessage(HttpMethod.Get, $"/api/public/complaints/{reference}/messages");
        guestRead.Headers.Add("X-Guest-Access-Token", token);
        var read = await Client.SendAsync(guestRead);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var json = await read.Content.ReadAsStringAsync();
        Assert.Contains("Additional information from guest.", json);
        Assert.DoesNotContain("Confidential staff note", json);
    }

    [Fact]
    public async Task Complaint_Messages_Cannot_Be_Read_Across_Tenants()
    {
        using var request = AuthorizedRequest(HttpMethod.Get,
            $"/api/organizations/{_organizationBId}/complaints/{_complaintAId}/messages");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }



    [Fact]
    public async Task Attachment_File_Survives_Exception_After_Database_Commit()
    {
        using var upload = AuthorizedRequest(HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/attachments");

        using var multipart = new MultipartFormDataContent();
        multipart.Add(
            new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.7\nCommit fault test\n")),
            "file",
            "commit-fault.pdf");
        upload.Content = multipart;

        _commitFault.Arm();
        try
        {
            using var response = await Client.SendAsync(upload);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.True(_commitFault.WasTriggered, "The commit fault was not triggered.");
        }
        finally
        {
            _commitFault.Disarm();
        }

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

        var row = await db.ComplaintAttachments.AsNoTracking()
            .SingleAsync(a => a.ComplaintId == _complaintAId);

        Assert.NotNull(row.StorageKey);

        var storage = scope.ServiceProvider.GetRequiredService<IAttachmentStorage>();
        await using var storedFile = await storage.OpenReadAsync(
            row.StorageKey!, CancellationToken.None);

        Assert.NotNull(storedFile);
        Assert.Equal((int)'%', storedFile.ReadByte());
        Assert.True(await db.OrganizationAuditEvents.AnyAsync(
            a => a.OrganizationId == _organizationAId &&
                 a.EventType == "ComplaintAttachmentUploaded"));
    }

    [Fact]
    public async Task Activity_Cursor_Paginates_Without_Duplicates_And_Rejects_Invalid_Cursors()
    {
        var timestamp = DateTime.UtcNow.AddMinutes(-2);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var complaint = await db.Complaints.SingleAsync(
                c => c.Id == _complaintAId);
            complaint.SubmittedAt = timestamp.AddMinutes(-5);

            for (var i = 0; i < 3; i++)
            {
                db.ComplaintPriorityHistory.Add(new ComplaintPriorityHistory
                {
                    OrganizationId = _organizationAId,
                    ComplaintId = _complaintAId,
                    PreviousPriority = "Normal",
                    NewPriority = "High",
                    ChangedByUserId = _userId,
                    OccurredAt = timestamp
                });
            }

            db.ComplaintMessages.Add(new ComplaintMessage
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                AuthorUserId = _userId,
                MessageType = "InternalNote",
                Body = "Pagination test",
                CreatedAt = timestamp
            });

            await db.SaveChangesAsync();
        }

        var baseUrl =
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/activity";

        string? cursor = null;
        string? firstCursor = null;
        var seen = new HashSet<string>();
        var eventTypes = new List<string>();

        for (var page = 0; page < 5; page++)
        {
            var url = baseUrl + "?limit=1";

            if (cursor is not null)
                url += "&cursor=" + Uri.EscapeDataString(cursor);

            using var request = AuthorizedRequest(HttpMethod.Get, url);
            using var response = await Client.SendAsync(request);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            var root = json.RootElement;
            var items = root.GetProperty("items");

            Assert.Equal(1, items.GetArrayLength());

            var item = items[0];
            var key = item.GetProperty("source").GetString() + ":" +
                      item.GetProperty("sourceId").GetInt64();

            Assert.True(seen.Add(key), "Duplicate timeline event: " + key);

            eventTypes.Add(item.GetProperty("eventType").GetString()!);

            var hasMore = root.GetProperty("hasMore").GetBoolean();

            Assert.Equal(page < 4, hasMore);

            cursor = root.GetProperty("nextCursor").ValueKind ==
                     JsonValueKind.Null
                ? null
                : root.GetProperty("nextCursor").GetString();

            if (page == 0)
                firstCursor = cursor;

            if (hasMore)
                Assert.False(string.IsNullOrEmpty(cursor));
            else
                Assert.Null(cursor);
        }

        Assert.Equal(5, seen.Count);
        Assert.Equal("InternalNote", eventTypes[0]);
        Assert.All(eventTypes.Skip(1).Take(3),
            type => Assert.Equal("PriorityChanged", type));
        Assert.Equal("ComplaintSubmitted", eventTypes[4]);

        using (var invalid = AuthorizedRequest(
            HttpMethod.Get, baseUrl + "?cursor=invalid!"))
        {
            using var response = await Client.SendAsync(invalid);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using (var wrongComplaint = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintBId}/activity" +
            "?cursor=" + Uri.EscapeDataString(firstCursor!)))
        {
            using var response = await Client.SendAsync(wrongComplaint);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task Activity_Owner_Sees_Chronological_Events_Without_Message_Bodies()
    {
        var now = DateTime.UtcNow;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var complaint = await db.Complaints.SingleAsync(
                c => c.Id == _complaintAId);
            complaint.SubmittedAt = now.AddMinutes(-30);

            db.ComplaintPriorityHistory.Add(new ComplaintPriorityHistory
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                PreviousPriority = "Normal",
                NewPriority = "High",
                ChangedByUserId = _userId,
                OccurredAt = now.AddMinutes(-10)
            });

            db.ComplaintMessages.Add(new ComplaintMessage
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                AuthorUserId = _userId,
                MessageType = "InternalNote",
                Body = "Sensitive internal timeline test content",
                CreatedAt = now.AddMinutes(-5)
            });

            await db.SaveChangesAsync();
        }

        using var request = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/activity?limit=10");

        using var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Sensitive internal timeline test content", body);

        using var json = JsonDocument.Parse(body);
        var items = json.RootElement.GetProperty("items");

        Assert.Equal(3, items.GetArrayLength());
        Assert.Equal("InternalNote",
            items[0].GetProperty("eventType").GetString());
        Assert.Equal("PriorityChanged",
            items[1].GetProperty("eventType").GetString());
        Assert.Equal("ComplaintSubmitted",
            items[2].GetProperty("eventType").GetString());
        Assert.False(json.RootElement.GetProperty("hasMore").GetBoolean());

        using var limitedRequest = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/activity?limit=1");

        using var limitedResponse = await Client.SendAsync(limitedRequest);
        Assert.Equal(HttpStatusCode.OK, limitedResponse.StatusCode);

        using var limitedJson = JsonDocument.Parse(
            await limitedResponse.Content.ReadAsStringAsync());

        Assert.Single(limitedJson.RootElement.GetProperty("items").EnumerateArray());
        Assert.True(limitedJson.RootElement.GetProperty("hasMore").GetBoolean());
    }

    [Fact]
    public async Task Activity_Denies_Cross_Tenant_And_Unassigned_Handler_Access()
    {
        using (var crossTenant = AuthorizedRequest(
            HttpMethod.Get,
            $"/api/organizations/{_organizationBId}/complaints/{_complaintBId}/activity"))
        {
            using var response = await Client.SendAsync(crossTenant);
            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        }

        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);

        using (var unassigned = AuthorizedRequestAs(
            handler.UserId,
            HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/activity"))
        {
            using var response = await Client.SendAsync(unassigned);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var complaint = await db.Complaints.SingleAsync(
                c => c.Id == _complaintAId);

            complaint.AssignedToUserId = handler.UserId;
            await db.SaveChangesAsync();
        }

        using var assigned = AuthorizedRequestAs(
            handler.UserId,
            HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/activity");

        using var assignedResponse = await Client.SendAsync(assigned);
        Assert.Equal(HttpStatusCode.OK, assignedResponse.StatusCode);
    }

    [Fact]
    public async Task Attachment_Upload_Download_Visibility_And_Soft_Delete_Are_Enforced()
    {
        var complainant = await CreateConfirmedUserAsync("attachment-complainant@example.invalid");
        var reference = await GetComplaintReferenceAsync(complainant);
        var upload = AuthorizedRequest(HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/attachments?visibility=Internal");
        using (var multipart = new MultipartFormDataContent())
        {
            multipart.Add(new ByteArrayContent(Encoding.ASCII.GetBytes("%PDF-1.7\nCCMS attachment test\n")), "file", "evidence.pdf");
            upload.Content = multipart;
            var response = await Client.SendAsync(upload);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var attachmentId = document.RootElement.GetProperty("id").GetInt64();

            using var staffList = AuthorizedRequest(HttpMethod.Get,
                $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/attachments");
            var listed = await Client.SendAsync(staffList);
            Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
            Assert.Contains("Internal", await listed.Content.ReadAsStringAsync());

            using var publicList = AuthorizedRequestAs(complainant, HttpMethod.Get, $"/api/public/complaints/{reference}/attachments");
            var publicRows = await Client.SendAsync(publicList);
            Assert.Equal(HttpStatusCode.OK, publicRows.StatusCode);
            Assert.DoesNotContain("evidence.pdf", await publicRows.Content.ReadAsStringAsync());

            using var staffDownload = AuthorizedRequest(HttpMethod.Get,
                $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/attachments/{attachmentId}/download");
            var download = await Client.SendAsync(staffDownload);
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
            Assert.Equal("application/pdf", download.Content.Headers.ContentType!.MediaType);
            Assert.Equal("%PDF-1.7\nCCMS attachment test\n", await download.Content.ReadAsStringAsync());

            using var publicDownload = AuthorizedRequest(HttpMethod.Get,
                $"/api/public/complaints/{reference}/attachments/{attachmentId}");
            Assert.Equal(HttpStatusCode.NotFound, (await Client.SendAsync(publicDownload)).StatusCode);

            using var delete = AuthorizedRequest(HttpMethod.Delete,
                $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/attachments/{attachmentId}?reason=Test+cleanup");
            Assert.Equal(HttpStatusCode.NoContent, (await Client.SendAsync(delete)).StatusCode);
        }

        using var verifyScope = Factory.Services.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var row = await db.ComplaintAttachments.SingleAsync();
        Assert.NotNull(row.DeletedAt);
        Assert.Equal(_userId, row.DeletedByUserId);
        Assert.NotNull(row.StorageKey); // Bytes remain private during the retention period.
        Assert.Null(row.PurgedAt);
        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a => a.EventType == "ComplaintAttachmentUploaded"));
        Assert.True(await db.OrganizationAuditEvents.AnyAsync(a => a.EventType == "ComplaintAttachmentDeleted"));
    }

    [Fact]
    public async Task Attachment_Cannot_Be_Accessed_Through_Another_Tenant_Route()
    {
        using var request = AuthorizedRequest(HttpMethod.Get,
            $"/api/organizations/{_organizationBId}/complaints/{_complaintAId}/attachments");
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }


    [Fact]
    public async Task Stored_Photo_Cleanup_Dry_Run_Changes_Nothing_And_Apply_Cleans_Once_And_Updates_Size_And_Hash()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<ComplaintManagement.Api.Attachments.IAttachmentStorage>();

        // Files are stored exactly as an older version of the app would have kept them: not cleaned.
        async Task<ComplaintAttachment> Seed(byte[] content, string contentType, string name)
        {
            var clean = TestImages.Picture(contentType == "image/png" ? SkiaSharp.SKEncodedImageFormat.Png : SkiaSharp.SKEncodedImageFormat.Jpeg);
            await using var source = new MemoryStream(clean);
            var saved = await storage.SaveAsync(source, name, CancellationToken.None);
            await storage.ReplaceAsync(saved.StorageKey, content, CancellationToken.None);
            var row = new ComplaintAttachment
            {
                OrganizationId = _organizationAId, ComplaintId = _complaintAId, StorageKey = saved.StorageKey,
                OriginalFileName = name, ContentType = contentType, SizeBytes = content.LongLength,
                Sha256Hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)), Visibility = "Public", CreatedAt = DateTime.UtcNow
            };
            db.ComplaintAttachments.Add(row);
            await db.SaveChangesAsync();
            return row;
        }

        var dirtyPng = TestImages.PngWithTextChunk(TestImages.Picture(SkiaSharp.SKEncodedImageFormat.Png));
        var dirtyJpeg = TestImages.JpegWithMetadata(TestImages.Picture(SkiaSharp.SKEncodedImageFormat.Jpeg), 6);
        var cleanPng = TestImages.Picture(SkiaSharp.SKEncodedImageFormat.Png);
        var png = await Seed(dirtyPng, "image/png", "a.png");
        var jpeg = await Seed(dirtyJpeg, "image/jpeg", "b.jpg");
        var clean = await Seed(cleanPng, "image/png", "c.png");
        var tamperedOriginal = await Seed(dirtyPng, "image/png", "d.png");
        await storage.ReplaceAsync(tamperedOriginal.StorageKey!, TestImages.Picture(SkiaSharp.SKEncodedImageFormat.Png, 8, 8), CancellationToken.None);

        async Task<byte[]> Read(string key)
        {
            await using var stream = (await storage.OpenReadAsync(key, CancellationToken.None))!;
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer);
            return buffer.ToArray();
        }

        var dry = await new ComplaintManagement.Api.Attachments.StoredPhotoCleaner(db, storage)
            .RunAsync(apply: false, log: null, CancellationToken.None);
        Assert.False(dry.Applied);
        Assert.Equal((4, 2, 1, 1), (dry.Scanned, dry.Cleaned, dry.AlreadyClean, dry.ChangedOnDisk));
        Assert.Equal(dirtyPng, await Read(png.StorageKey!));
        Assert.Equal(dirtyPng.LongLength, (await db.ComplaintAttachments.AsNoTracking().SingleAsync(a => a.Id == png.Id)).SizeBytes);

        var applied = await new ComplaintManagement.Api.Attachments.StoredPhotoCleaner(db, storage)
            .RunAsync(apply: true, log: null, CancellationToken.None);
        Assert.Equal((4, 2, 0), (applied.Scanned, applied.Cleaned, applied.Failed));

        foreach (var (row, original) in new[] { (png, dirtyPng), (jpeg, dirtyJpeg) })
        {
            var stored = await db.ComplaintAttachments.AsNoTracking().SingleAsync(a => a.Id == row.Id);
            var onDisk = await Read(stored.StorageKey!);
            Assert.False(TestImages.Contains(onDisk, TestImages.Secret));
            Assert.NotEqual(original, onDisk);
            Assert.Equal(onDisk.LongLength, stored.SizeBytes);
            Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(onDisk)), stored.Sha256Hash);
            Assert.Equal(row.OriginalFileName, stored.OriginalFileName);
        }
        Assert.Equal(cleanPng, await Read(clean.StorageKey!));

        // A second run finds nothing to do and leaves every file byte-for-byte as it is.
        var before = await Read(jpeg.StorageKey!);
        var again = await new ComplaintManagement.Api.Attachments.StoredPhotoCleaner(db, storage)
            .RunAsync(apply: true, log: null, CancellationToken.None);
        Assert.Equal((0, 3, 1), (again.Cleaned, again.AlreadyClean, again.ChangedOnDisk));
        Assert.Equal(before, await Read(jpeg.StorageKey!));

        // The attachment still downloads through the normal route with the stored hash.
        using var download = AuthorizedRequest(HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/attachments/{png.Id}/download");
        Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(download)).StatusCode);
    }

    [Fact]
    public async Task Attachment_Database_Rejects_Organization_And_Complaint_Tenant_Mismatch()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        db.ComplaintAttachments.Add(new ComplaintAttachment
        {
            OrganizationId = _organizationBId,
            ComplaintId = _complaintAId,
            StorageKey = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
            OriginalFileName = "evidence.pdf",
            ContentType = "application/pdf",
            SizeBytes = 16,
            Sha256Hash = new string('A', 64),
            Visibility = "Public",
            CreatedAt = DateTime.UtcNow
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task Guest_Can_Upload_And_Download_Public_Attachment_With_Guest_Token()
    {
        using (var enable = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            enable.Content = JsonContent.Create(new { allowRegisteredSubmissions = true, allowGuestSubmissions = true });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(enable)).StatusCode);
        }
        var created = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { subject = "Guest attachment", description = "Supporting evidence.", guestName = "Guest Person", guestEmail = "guest-file@example.com" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var doc = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var reference = doc.RootElement.GetProperty("reference").GetString()!;
        var token = doc.RootElement.GetProperty("guestAccessToken").GetString()!;

        var uploadedPng = TestImages.PngWithTextChunk(TestImages.Picture(SkiaSharp.SKEncodedImageFormat.Png));
        using var upload = new HttpRequestMessage(HttpMethod.Post, $"/api/public/complaints/{reference}/attachments");
        upload.Headers.Add("X-Guest-Access-Token", token);
        using (var multipart = new MultipartFormDataContent())
        {
            multipart.Add(new ByteArrayContent(uploadedPng), "file", "photo.png");
            upload.Content = multipart;
            var response = await Client.SendAsync(upload);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var attachmentDoc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var id = attachmentDoc.RootElement.GetProperty("id").GetInt64();

            using var downloadRequest = new HttpRequestMessage(HttpMethod.Get, $"/api/public/complaints/{reference}/attachments/{id}");
            downloadRequest.Headers.Add("X-Guest-Access-Token", token);
            var download = await Client.SendAsync(downloadRequest);
            Assert.Equal(HttpStatusCode.OK, download.StatusCode);
            Assert.Equal("image/png", download.Content.Headers.ContentType!.MediaType);
            var downloaded = await download.Content.ReadAsByteArrayAsync();
            Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, downloaded[..8]);
            Assert.False(TestImages.Contains(downloaded, TestImages.Secret));
            Assert.Equal(downloaded.LongLength, attachmentDoc.RootElement.GetProperty("sizeBytes").GetInt64());
            Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(downloaded)),
                attachmentDoc.RootElement.GetProperty("sha256Hash").GetString());
        }
    }

    [Fact]
    public async Task Attachment_Rejects_Mismatched_File_Extension_And_Content()
    {
        using var upload = AuthorizedRequest(HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/attachments");
        using (var multipart = new MultipartFormDataContent())
        {
            multipart.Add(new ByteArrayContent(Encoding.ASCII.GetBytes("this is not a PDF")), "file", "spoofed.pdf");
            upload.Content = multipart;
            var response = await Client.SendAsync(upload);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.Empty(await db.ComplaintAttachments.ToListAsync());
    }

    private async Task<string> GetComplaintReferenceAsync(int? submitterId = null)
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

    [Fact]
    public async Task Registration_Responds_The_Same_For_New_And_Existing_Emails()
    {
        const string password = "FreshAccess!2026";
        const string email = "repeat-recipient@example.invalid";
        object Body(string value) => new
        {
            fullName = "Repeat Recipient", email = value, password, confirmPassword = password
        };

        using var first = await Client.PostAsJsonAsync("/api/auth/register", Body(email));
        var firstEmail = _emailService.LastHtmlBody;
        using var second = await Client.PostAsJsonAsync("/api/auth/register", Body(email));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(first.StatusCode, second.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await second.Content.ReadAsStringAsync());
        Assert.Contains("/verify-email", firstEmail);
        Assert.DoesNotContain("/verify-email", _emailService.LastHtmlBody);
        Assert.Contains("already has an account", _emailService.LastHtmlBody);
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.Equal(1, await db.Users.CountAsync(u => u.Email == email));
    }

    [Fact]
    public async Task Unverified_Account_Is_Not_Revealed_By_A_Wrong_Password()
    {
        const string email = "unverified-signin@example.invalid";
        const string password = "FreshAccess!2026";
        using var registered = await Client.PostAsJsonAsync("/api/auth/register",
            new { fullName = "Unverified Person", email, password, confirmPassword = password });
        Assert.Equal(HttpStatusCode.Created, registered.StatusCode);

        using var wrong = await Client.PostAsJsonAsync("/api/auth/login",
            new { email, password = "WrongAccess!2026" });
        using var unknown = await Client.PostAsJsonAsync("/api/auth/login",
            new { email = "nobody@example.invalid", password = "WrongAccess!2026" });
        using var right = await Client.PostAsJsonAsync("/api/auth/login", new { email, password });

        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal(unknown.StatusCode, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, right.StatusCode);
    }

    [Fact]
    public async Task Complaint_List_Is_Paginated()
    {
        using var request = AuthorizedRequest(HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints?page=1&pageSize=1");
        using var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetArrayLength() <= 1);
        Assert.True(response.Headers.Contains("X-Total-Count"));

        using var tooLarge = AuthorizedRequest(HttpMethod.Get,
            $"/api/organizations/{_organizationAId}/complaints?pageSize=101");
        using var rejected = await Client.SendAsync(tooLarge);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
    }

    [Fact]
    public async Task Attachment_Cleanup_Purges_Expired_Files_And_Audits_Purges_And_Skips()
    {
        var goodKey = new string('A', 64);
        var badKey = "invalid-storage-key";
        long goodId, badId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            ComplaintAttachment Expired(string key, int daysAgo) => new()
            {
                OrganizationId = _organizationAId, ComplaintId = _complaintAId, StorageKey = key,
                OriginalFileName = "old.txt", ContentType = "text/plain; charset=utf-8", SizeBytes = 1,
                Sha256Hash = new string('0', 64), CreatedAt = DateTime.UtcNow.AddDays(-60),
                DeletedAt = DateTime.UtcNow.AddDays(-daysAgo)
            };
            var good = Expired(goodKey, 45);
            var bad = Expired(badKey, 40);
            db.ComplaintAttachments.AddRange(good, bad);
            await db.SaveChangesAsync();
            (goodId, badId) = (good.Id, bad.Id);
        }

        var worker = new ComplaintManagement.Api.Attachments.AttachmentRetentionWorker(
            Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<ComplaintManagement.Api.Attachments.AttachmentRetentionWorker>.Instance,
            Microsoft.Extensions.Options.Options.Create(
                new ComplaintManagement.Api.Attachments.AttachmentStorageOptions { RetentionDays = 30, PurgeIntervalHours = 1 }));

        Assert.Equal((1, 1), await worker.PurgeExpiredAsync(CancellationToken.None));

        using var verify = Factory.Services.CreateScope();
        var verifyDb = verify.ServiceProvider.GetRequiredService<ComplaintDbContext>();
        Assert.NotNull((await verifyDb.ComplaintAttachments.AsNoTracking().SingleAsync(a => a.Id == goodId)).PurgedAt);
        Assert.Null((await verifyDb.ComplaintAttachments.AsNoTracking().SingleAsync(a => a.Id == badId)).PurgedAt);
        Assert.Single(await verifyDb.OrganizationAuditEvents.Where(e => e.EventType == "ComplaintAttachmentPurged").ToListAsync());
        Assert.Single(await verifyDb.OrganizationAuditEvents.Where(e => e.EventType == "ComplaintAttachmentPurgeSkipped").ToListAsync());
    }

    [Fact]
    public async Task Server_Rejects_Role_Changes_And_Deactivation_Aimed_At_The_Owner()
    {
        var administrator = await CreateMemberAsync("OrganizationAdministrator", _organizationAId);
        int ownerMembershipId;
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            ownerMembershipId = await db.OrganizationMemberships
                .Where(m => m.OrganizationId == _organizationAId && m.UserId == _userId)
                .Select(m => m.Id).SingleAsync();
        }
        var path = $"/api/organizations/{_organizationAId}/members/{ownerMembershipId}";

        foreach (var actorId in new[] { _userId, administrator.UserId })
        {
            using var change = AuthorizedRequestAs(actorId, HttpMethod.Patch, path + "/role");
            change.Content = JsonContent.Create(new { role = "ComplaintHandler" });
            using var changed = await Client.SendAsync(change);
            Assert.False(changed.IsSuccessStatusCode);

            using var delete = AuthorizedRequestAs(actorId, HttpMethod.Delete, path);
            using var deleted = await Client.SendAsync(delete);
            Assert.Equal(HttpStatusCode.Forbidden, deleted.StatusCode);
        }
    }

    private async Task<(int UserId, int MembershipId)> CreateMemberAsync(string role, int organizationId)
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

    private async Task<string> CreateInvitationAsync(string email)
    {
        using var request = AuthorizedRequest(HttpMethod.Post, $"/api/organizations/{_organizationAId}/invitations");
        request.Content = JsonContent.Create(new { email, role = "ComplaintHandler" });
        var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return ExtractInvitationToken(_emailService.LastHtmlBody);
    }

    private async Task<int> CreateConfirmedUserAsync(string email)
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

    private static string ExtractInvitationToken(string html)
    {
        var match = Regex.Match(html, "#token=([A-Za-z0-9_-]+)");
        Assert.True(match.Success, "Invitation email did not contain the expected token fragment.");
        return match.Groups[1].Value;
    }

    private HttpRequestMessage AuthorizedRequest(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        return AuthorizedRequestAs(_userId, method, path);
    }

    private HttpRequestMessage AuthorizedRequestAs(int userId, HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", CreateToken(userId));
        return request;
    }

    private string CreateToken(int userId)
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


    private sealed class FailAfterCommitInterceptor : DbTransactionInterceptor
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

    private sealed class CapturingEmailService : IEmailService
    {
        public string LastRecipient { get; private set; } = string.Empty;
        public string LastHtmlBody { get; private set; } = string.Empty;
        public int SuccessfulSendCount { get; private set; }
        public int FailNextSends { get; set; }

        public Task SendEmailAsync(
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
            return Task.CompletedTask;
        }
    }

    private HttpClient Client => _client ?? throw new InvalidOperationException("Test client not initialized.");
    private WebApplicationFactory<Program> Factory => _factory ?? throw new InvalidOperationException("Factory not initialized.");

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_factory is not null) await _factory.DisposeAsync();
        if (!string.IsNullOrWhiteSpace(_storageRoot) && Directory.Exists(_storageRoot))
            Directory.Delete(_storageRoot, recursive: true);
        if (_databaseName.Length > 0) await _sqlServer.DropAsync(_databaseName);
    }
}

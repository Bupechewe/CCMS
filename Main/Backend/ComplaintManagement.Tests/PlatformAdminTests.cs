using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services.Accounts;
using ComplaintManagement.Application.Services.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace ComplaintManagement.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class PlatformAdminTests(SqlServerFixture sqlServer) : PlatformTestBase(sqlServer)
{
    private const string Secret = "FirstAdmin1!";

    private async Task<BootstrapOutcome> BootstrapAsync(string? email, string? password)
    {
        using var scope = Factory.Services.CreateScope();
        var bootstrapper = ActivatorUtilities.CreateInstance<PlatformAdminBootstrapper>(scope.ServiceProvider,
            Options.Create(new PlatformAdminOptions { Email = email, FullName = "First Admin", Password = password }));
        return await bootstrapper.RunAsync(Ct);
    }

    [Fact]
    public async Task TheFirstAdministrator_IsCreatedOnAnExistingDatabase_AndMustChangeThePassword()
    {
        const string email = "first-admin@example.invalid";
        Assert.Equal(BootstrapOutcome.Created, await BootstrapAsync(email, Secret));
        Assert.Equal(BootstrapOutcome.AlreadyPresent, await BootstrapAsync("second@example.invalid", Secret));

        var admin = await Db(db => db.Users.SingleAsync(u => u.Email == email, Ct));
        Assert.True(admin is { IsPlatformAccount: true, MustChangePassword: true, EmailConfirmed: true, IsActive: true });
        Assert.DoesNotContain(Secret, ReadLog());

        var session = await SignInAsync(email, Secret);
        Assert.Contains("\"mustChangePassword\":true", session.Body);
        Assert.Contains("\"isPlatformAdmin\":true", session.Body);
        var blocked = await ReadAsync(admin.Id, HttpMethod.Get, "/api/admin/accounts", expected: HttpStatusCode.Forbidden);
        Assert.Equal("password_change_required", blocked.GetProperty("code").GetString());
        await ReadAsync(admin.Id, HttpMethod.Get, "/api/me");
        await ReadAsync(admin.Id, HttpMethod.Post, "/api/me/password",
            new { currentPassword = Secret, newPassword = Secret }, HttpStatusCode.BadRequest);
        await ReadAsync(admin.Id, HttpMethod.Post, "/api/me/password",
            new { currentPassword = Secret, newPassword = "Chosen123!" }, HttpStatusCode.NoContent);
        await ReadAsync(admin.Id, HttpMethod.Get, "/api/admin/accounts");
    }

    [Fact]
    public async Task AnExistingAccount_IsNeverPromoted()
    {
        var (userId, email) = await CreateAccountAsync();

        Assert.Equal(BootstrapOutcome.Skipped, await BootstrapAsync(email, Secret));

        Assert.False(await Db(db => PlatformRoles.IsAdminAsync(db, userId, Ct)));
        Assert.False((await UserAsync(userId)).IsPlatformAccount);
        Assert.Contains("existing accounts are never promoted", ReadLog());
    }

    [Theory]
    [InlineData(null, Secret)]
    [InlineData("admin@example.invalid", null)]
    [InlineData("admin@example.invalid", "weak")]
    [InlineData("not-an-email", Secret)]
    public async Task IncompleteSettings_CreateNothing_AndSayWhy(string? email, string? password)
    {
        Assert.Equal(BootstrapOutcome.Skipped, await BootstrapAsync(email, password));
        Assert.False(await Db(db => db.Users.AnyAsync(u => u.IsPlatformAccount, Ct)));
        Assert.Contains("no active platform administrator", ReadLog(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OrganizationOwners_AndVisitors_CannotReachAnyAdministrationEndpoint()
    {
        var endpoints = ApiEndpoints().Where(e => e.Path.StartsWith("/api/admin/", StringComparison.Ordinal)).ToList();
        Assert.Equal(17, endpoints.Count);
        foreach (var (method, path, _) in endpoints)
        {
            using var owner = AuthorizedRequest(method, path);
            owner.Content = JsonContent.Create(new { reason = "x", fullName = "X", email = "x@example.invalid" });
            using var asOwner = await Client.SendAsync(owner, Ct);
            Assert.True(asOwner.StatusCode == HttpStatusCode.Forbidden, $"{method} {path}: {asOwner.StatusCode}");

            using var anonymous = new HttpRequestMessage(method, path);
            using var asVisitor = await Client.SendAsync(anonymous, Ct);
            Assert.True(asVisitor.StatusCode == HttpStatusCode.Unauthorized, $"{method} {path}: {asVisitor.StatusCode}");
        }
    }

    [Fact]
    public async Task APlatformAccount_IsRefusedByEveryOtherEndpoint()
    {
        var (adminId, _) = await CreateAdminAsync();
        var reference = await ArrangeComplaintAsync(null);

        var open = ApiEndpoints().Where(e => e.OpenToPlatform).Select(e => $"{e.Method} {e.Template}").Order().ToList();
        // A new endpoint is closed to platform accounts unless someone deliberately adds it here.
        Assert.All(open, e => Assert.Matches(
            "^(GET|POST|PATCH|PUT) (api/admin/|api/auth/|api/me$|api/me/(profile|password|sessions/revoke|backup-codes|terms|terms/accept|deletion|checklist(/.*)?)$|api/public/legal/|api/health|api/client-errors)", e));

        var closed = ApiEndpoints(reference).Where(e => !e.OpenToPlatform).ToList();
        Assert.True(closed.Count > 60, $"Only {closed.Count} endpoints were found.");
        foreach (var (method, path, _) in closed)
        {
            using var request = AuthorizedRequestAs(adminId, method, path);
            using var response = await Client.SendAsync(request, Ct);
            var body = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden && body.Contains("platform_account_restricted"),
                $"{method} {path}: {(int)response.StatusCode} {body}");
        }
    }

    [Fact]
    public async Task NoAdministrationAnswer_ContainsComplaintContent()
    {
        var (adminId, _) = await CreateAdminAsync();
        var complainant = await CreateOutsiderAsync();
        var reference = await ArrangeComplaintAsync(complainant);
        await Db(async db =>
        {
            var complaint = await db.Complaints.SingleAsync(c => c.Id == _complaintAId, Ct);
            complaint.Subject = "SENTINEL-SUBJECT";
            complaint.Description = "SENTINEL-DESCRIPTION";
            complaint.IsAnonymous = false;
            return await db.SaveChangesAsync(Ct);
        });
        await StaffMessageAsync(_userId, "PublicReply", "SENTINEL-MESSAGE");
        await ActAsync(adminId, $"organizations/{_organizationAId}/suspend");

        var paths = new[]
        {
            "accounts", "accounts?search=SENTINEL", $"accounts/{complainant}", $"accounts/{_userId}",
            "organizations", "organizations?search=SENTINEL", $"organizations/{_organizationAId}",
            $"organizations/{_organizationAId}/restore-preview", "admins", "audit?pageSize=100",
            $"audit?organizationId={_organizationAId}", "health", "overview"
        };
        foreach (var path in paths)
        {
            var body = (await ReadAsync(adminId, HttpMethod.Get, "/api/admin/" + path)).GetRawText();
            Assert.DoesNotContain("SENTINEL-SUBJECT", body);
            Assert.DoesNotContain("SENTINEL-DESCRIPTION", body);
            Assert.DoesNotContain("SENTINEL-MESSAGE", body);
            Assert.DoesNotContain(reference, body);
        }
    }

    [Fact]
    public async Task APlatformAccount_CannotOwnOrJoinAnOrganization()
    {
        var (adminId, email) = await CreateAdminAsync();
        await ReadAsync(adminId, HttpMethod.Post, "/api/organizations",
            new { name = "Admin Owned", slug = "admin-owned" }, HttpStatusCode.Forbidden);
        var token = await CreateInvitationAsync(email);
        await ReadAsync(adminId, HttpMethod.Post, "/api/organizations/invitations/accept",
            new { token }, HttpStatusCode.Forbidden);

        Assert.False(await Db(db => db.OrganizationMemberships.AnyAsync(m => m.UserId == adminId, Ct)));
    }

    [Theory]
    [InlineData("accounts/{user}/suspend")]
    [InlineData("accounts/{user}/restore")]
    [InlineData("accounts/{user}/unlock")]
    [InlineData("accounts/{user}/password-reset")]
    [InlineData("organizations/{organization}/suspend")]
    [InlineData("organizations/{organization}/restore")]
    [InlineData("admins/{user}/remove")]
    [InlineData("admins")]
    public async Task EveryChange_NeedsAReason(string path)
    {
        var (adminId, _) = await CreateAdminAsync();
        var (userId, _) = await CreateAccountAsync();
        path = path.Replace("{user}", userId.ToString()).Replace("{organization}", _organizationAId.ToString());
        var before = await Db(db => db.AccountAuditEvents.CountAsync(Ct));

        foreach (var reason in new[] { "", "   ", new string('r', 501) })
            await ReadAsync(adminId, HttpMethod.Post, "/api/admin/" + path,
                new { reason, fullName = "New Admin", email = "new-admin@example.invalid" }, HttpStatusCode.BadRequest);

        Assert.Equal(before, await Db(db => db.AccountAuditEvents.CountAsync(Ct)));
        Assert.True((await UserAsync(userId)).IsActive);
        Assert.False(await Db(db => db.Users.AnyAsync(u => u.Email == "new-admin@example.invalid", Ct)));
    }

    [Fact]
    public async Task Suspension_BlocksSignInRefreshAndAccessTokensAtOnce_AndRecordsWhoAndWhy()
    {
        var (adminId, _) = await CreateAdminAsync();
        var (userId, email) = await CreateAccountAsync();
        var session = await SignInAsync(email);

        await ActAsync(adminId, $"accounts/{userId}/suspend", "Reported abuse");

        // The next request with the token that was valid a moment ago is refused.
        using (var me = new HttpRequestMessage(HttpMethod.Get, "/api/me"))
        {
            me.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", session.Access);
            using var response = await Client.SendAsync(me, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using (var refresh = await RefreshAsync(session.Refresh))
            Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        using (var signIn = await Client.PostAsJsonAsync("/api/auth/login", new { email, password = AccountPassword }, Ct))
        {
            Assert.Equal(HttpStatusCode.Forbidden, signIn.StatusCode);
            var body = await signIn.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal("account_suspended", body.GetProperty("code").GetString());
            Assert.Contains("suspended by the platform administrator", body.GetProperty("message").GetString());
        }

        // Someone guessing learns nothing about the suspension.
        using (var wrong = await Client.PostAsJsonAsync("/api/auth/login", new { email, password = "Mistaken1!" }, Ct))
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        var record = await Db(db => db.AccountAuditEvents.SingleAsync(
            a => a.EventType == AccountAuditEventTypes.AccountSuspended, Ct));
        Assert.Equal((userId, adminId, "Reported abuse"), (record.UserId, record.ActorUserId, record.Reason));
        Assert.InRange(record.OccurredAt, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddSeconds(5));

        await ActAsync(adminId, $"accounts/{userId}/suspend", expected: HttpStatusCode.Conflict);
        await ActAsync(adminId, $"accounts/{userId}/restore", "Cleared");
        await SignInAsync(email);
        // Restoring does not bring an ended session back.
        using var stale = await RefreshAsync(session.Refresh);
        Assert.Equal(HttpStatusCode.Unauthorized, stale.StatusCode);
    }

    [Fact]
    public async Task ASuspendedAccount_LocksAndAnswersLikeAnyOther()
    {
        var (adminId, _) = await CreateAdminAsync();
        var (activeId, activeEmail) = await CreateAccountAsync();
        var (suspendedId, suspendedEmail) = await CreateAccountAsync();
        await ActAsync(adminId, $"accounts/{suspendedId}/suspend", "Reported abuse");

        async Task<(HttpStatusCode, string?)> TryAsync(string email, string password)
        {
            using var response = await Client.PostAsJsonAsync("/api/auth/login", new { email, password }, Ct);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            return (response.StatusCode, body.GetProperty("code").GetString());
        }

        // Five wrong passwords, then the right one, answered the same way for both accounts.
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            var expected = await TryAsync(activeEmail, "Mistaken1!");
            Assert.Equal(expected, await TryAsync(suspendedEmail, "Mistaken1!"));
        }

        var locked = (HttpStatusCode.Locked, (string?)"account_locked");
        Assert.Equal(locked, await TryAsync(activeEmail, AccountPassword));
        Assert.Equal(locked, await TryAsync(suspendedEmail, AccountPassword));
        Assert.Equal(locked, await TryAsync(suspendedEmail, "Mistaken1!"));
        Assert.True((await UserAsync(suspendedId)).LockoutEnd > DateTimeOffset.UtcNow);
        Assert.Equal(1, await Db(db => db.AccountAuditEvents.CountAsync(a =>
            a.EventType == AccountAuditEventTypes.AccountLockedOut && a.UserId == suspendedId, Ct)));
    }

    [Fact]
    public async Task Unlocking_LiftsTheLock_AndIsRecorded()
    {
        var (adminId, _) = await CreateAdminAsync();
        var (userId, email) = await CreateAccountAsync();
        for (var attempt = 1; attempt <= 5; attempt++)
            (await Client.PostAsJsonAsync("/api/auth/login", new { email, password = "Mistaken1!" }, Ct)).Dispose();

        var detail = await ReadAsync(adminId, HttpMethod.Get, $"/api/admin/accounts/{userId}");
        Assert.NotEqual(JsonValueKind.Null, detail.GetProperty("account").GetProperty("lockedUntil").ValueKind);

        await ActAsync(adminId, $"accounts/{userId}/unlock", "Called the help desk");
        await SignInAsync(email);
        await ActAsync(adminId, $"accounts/{userId}/unlock", expected: HttpStatusCode.Conflict);
        Assert.Equal(1, await Db(db => db.AccountAuditEvents.CountAsync(a =>
            a.EventType == AccountAuditEventTypes.AccountUnlocked && a.ActorUserId == adminId && a.UserId == userId, Ct)));
    }

    [Fact]
    public async Task AdministratorReset_OnlyEmailsACodeToTheHolder_AndNeverShowsIt()
    {
        var (adminId, _) = await CreateAdminAsync();
        var (userId, email) = await CreateAccountAsync();

        var answer = await ReadAsync(adminId, HttpMethod.Post, $"/api/admin/accounts/{userId}/password-reset",
            new { reason = "Forgot password", password = "Injected1!", email = "other@example.invalid" }, HttpStatusCode.Accepted);

        Assert.Equal(email, _emailService.LastRecipient);
        var code = ExtractCode(_emailService.LastHtmlBody);
        Assert.DoesNotContain(code, answer.GetRawText());
        var audit = await ReadAsync(adminId, HttpMethod.Get, "/api/admin/audit?pageSize=100");
        Assert.DoesNotContain(code, audit.GetRawText());
        Assert.Contains("Forgot password", audit.GetRawText());
        var detail = (await ReadAsync(adminId, HttpMethod.Get, $"/api/admin/accounts/{userId}")).GetRawText();
        Assert.DoesNotContain("password", detail, StringComparison.OrdinalIgnoreCase);
        // The extra fields changed nothing: administrators set neither passwords nor email addresses.
        Assert.Equal(email, (await UserAsync(userId)).Email);
        await SignInAsync(email);
        Assert.DoesNotContain(code, ReadLog());
    }

    [Fact]
    public async Task AdministratorEmails_AreLimitedToSixAMinute()
    {
        var (adminId, _) = await CreateAdminAsync();
        var (userId, _) = await CreateAccountAsync();
        var path = $"/api/admin/accounts/{userId}/password-reset";

        await ReadAsync(adminId, HttpMethod.Post, path, new { reason = "1" }, HttpStatusCode.Accepted);
        for (var attempt = 2; attempt <= 6; attempt++)
            await ReadAsync(adminId, HttpMethod.Post, path, new { reason = "again" }, HttpStatusCode.Conflict);
        await ReadAsync(adminId, HttpMethod.Post, path, new { reason = "again" }, HttpStatusCode.TooManyRequests);
        Assert.Equal(1, _emailService.SuccessfulSendCount);
    }

    [Fact]
    public async Task AdministrationSearch_AllowsSixtyPerAdministratorPerMinute()
    {
        var (adminId, _) = await CreateAdminAsync();
        for (var attempt = 1; attempt <= 60; attempt++)
            await ReadAsync(adminId, HttpMethod.Get, attempt % 2 == 0 ? "/api/admin/accounts?search=a" : "/api/admin/organizations?search=a");

        await ReadAsync(adminId, HttpMethod.Get, "/api/admin/accounts?search=a", expected: HttpStatusCode.TooManyRequests);
        var (otherAdmin, _) = await CreateAdminAsync();
        await ReadAsync(otherAdmin, HttpMethod.Get, "/api/admin/accounts?search=a");
    }

    [Fact]
    public async Task TheLastActiveAdministrator_CannotBeRemovedOrSuspended()
    {
        var (first, _) = await CreateAdminAsync();
        // An administrator who has not yet verified their address cannot sign in, so does not count.
        await CreateAdminAsync(verified: false);

        await ActAsync(first, $"admins/{first}/remove", expected: HttpStatusCode.Conflict);
        await ActAsync(first, $"accounts/{first}/suspend", expected: HttpStatusCode.Conflict);
        Assert.True((await UserAsync(first)).IsActive);

        var (second, _) = await CreateAdminAsync();
        await ActAsync(first, $"accounts/{second}/suspend");
        await ActAsync(first, $"admins/{first}/remove", expected: HttpStatusCode.Conflict);
        await ActAsync(first, $"accounts/{second}/restore");
        await ActAsync(first, $"admins/{second}/remove", "Left the team");
        Assert.False(await Db(db => PlatformRoles.IsAdminAsync(db, second, Ct)));
        await ActAsync(first, $"accounts/{first}/suspend", expected: HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task TwoAdministratorsRemovingEachOther_LeaveOne()
    {
        var (first, _) = await CreateAdminAsync();
        var (second, _) = await CreateAdminAsync();
        async Task<HttpStatusCode> Remove(int actor, int target)
        {
            using var request = AuthorizedRequestAs(actor, HttpMethod.Post, $"/api/admin/admins/{target}/remove");
            request.Content = JsonContent.Create(new { reason = "Both at once" });
            using var response = await Client.SendAsync(request, Ct);
            return response.StatusCode;
        }

        await Task.WhenAll(Remove(first, second), Remove(second, first));

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintManagement.Infrastructure.Data.ComplaintDbContext>();
        Assert.True(await PlatformAdminAccounts.Active(db).AnyAsync(Ct));
    }

    [Fact]
    public async Task AddingAndRemovingAdministrators()
    {
        var (adminId, _) = await CreateAdminAsync();
        var (_, existing) = await CreateAccountAsync();
        await ReadAsync(adminId, HttpMethod.Post, "/api/admin/admins",
            new { fullName = "Taken", email = existing, reason = "Add" }, HttpStatusCode.Conflict);

        const string email = "second-admin@example.invalid";
        var added = await ReadAsync(adminId, HttpMethod.Post, "/api/admin/admins",
            new { fullName = "Second Admin", email, reason = "Cover" }, HttpStatusCode.Created);
        var secondId = added.GetProperty("id").GetInt32();
        Assert.Equal(email, _emailService.LastRecipient);
        var code = ExtractCode(_emailService.LastHtmlBody);
        Assert.DoesNotContain(code, added.GetRawText());

        // The new administrator sets their own password with the emailed code.
        using (var reset = await Client.PostAsJsonAsync("/api/auth/reset-password",
            new { email, code, newPassword = "MyOwn123!", confirmPassword = "MyOwn123!" }, Ct))
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        var session = await SignInAsync(email, "MyOwn123!");
        await ReadAsync(secondId, HttpMethod.Get, "/api/admin/admins");

        await ActAsync(adminId, $"admins/{secondId}/remove", "Rota ended");
        using (var refresh = await RefreshAsync(session.Refresh))
            Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        using (var signIn = await Client.PostAsJsonAsync("/api/auth/login", new { email, password = "MyOwn123!" }, Ct))
            Assert.Equal(HttpStatusCode.Unauthorized, signIn.StatusCode);

        await ReadAsync(adminId, HttpMethod.Post, "/api/admin/admins",
            new { fullName = "Second Admin", email, reason = "Back again" }, HttpStatusCode.Created);
        await SignInAsync(email, "MyOwn123!");
        var events = await Db(db => db.AccountAuditEvents.Where(a => a.UserId == secondId && a.ActorUserId == adminId)
            .OrderBy(a => a.Id).Select(a => a.EventType + ":" + a.Reason).ToListAsync(Ct));
        Assert.Equal(["PlatformAdminAdded:Cover", "PlatformAdminRemoved:Rota ended", "PlatformAdminAdded:Back again"], events);
    }

    [Fact]
    public async Task Health_ReportsDatabaseEmailAndJobs_WithoutDetails()
    {
        var (adminId, _) = await CreateAdminAsync();
        var health = await ReadAsync(adminId, HttpMethod.Get, "/api/admin/health");

        Assert.Contains(health.GetProperty("checks").EnumerateArray(),
            c => c.GetProperty("name").GetString() == "database" && c.GetProperty("status").GetString() == "Healthy");
        Assert.Equal(0, health.GetProperty("email").GetProperty("pending").GetInt32());
        var jobs = health.GetProperty("jobs").EnumerateArray().Select(j => j.GetProperty("name").GetString()).ToList();
        Assert.Contains("Attachment cleanup", jobs);
        Assert.Contains("Account cleanup", jobs);
        Assert.DoesNotContain("Server=", health.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Every controller endpoint, with its route values filled in with real records.</summary>
    private List<ApiEndpoint> ApiEndpoints(string reference = "CMP-UNKNOWN")
    {
        var source = Factory.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>();
        var result = new List<ApiEndpoint>();
        foreach (var endpoint in source.Endpoints.OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>())
        {
            var methods = endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()?.HttpMethods;
            if (methods is null || endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.Controllers.ControllerActionDescriptor>() is null)
                continue;
            var template = endpoint.RoutePattern.RawText!.TrimStart('/');
            var path = "/" + System.Text.RegularExpressions.Regex.Replace(template, @"\{(\w+)[^}]*\}", match => match.Groups[1].Value switch
            {
                "organizationId" => _organizationAId.ToString(),
                "complaintId" => _complaintAId.ToString(),
                "reference" => reference,
                "slug" => _organizationASlug,
                _ => "1"
            });
            var open = endpoint.Metadata.GetMetadata<ComplaintManagement.Api.Security.AllowPlatformAccountAttribute>() is not null;
            result.AddRange(methods.Select(m => new ApiEndpoint(new HttpMethod(m), path, open) { Template = template }));
        }

        return result;
    }

    private sealed record ApiEndpoint(HttpMethod Method, string Path, bool OpenToPlatform)
    {
        public string Template { get; init; } = string.Empty;

        public void Deconstruct(out HttpMethod method, out string path, out bool open) =>
            (method, path, open) = (Method, Path, OpenToPlatform);
    }
}

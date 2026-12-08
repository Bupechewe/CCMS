using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ComplaintManagement.Application.Services.Accounts;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ComplaintManagement.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class AccountDeletionTests(SqlServerFixture sqlServer) : PlatformTestBase(sqlServer)
{
    [Theory]
    [InlineData(null)]
    [InlineData("OrganizationAdministrator")]
    [InlineData("ComplaintHandler")]
    [InlineData("Member")]
    [InlineData("Complainant")]
    public async Task ARequest_DeactivatesAtOnce_EndsEverySession_AndEmailsTheCancelDate(string? role)
    {
        var (userId, email) = await CreateAccountAsync();
        if (role is not null) await AddMembershipAsync(userId, _organizationAId, role);
        var session = await SignInAsync(email);
        var other = await SignInAsync(email);

        using var wrong = await RequestDeletionAsync(session.Access, "Wrong1!pass");
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.True((await UserAsync(userId)).IsActive);

        using var response = await RequestDeletionAsync(session.Access);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cancelBy = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("cancelBy").GetDateTime();
        Assert.InRange(cancelBy, DateTime.UtcNow.AddDays(30).AddMinutes(-2), DateTime.UtcNow.AddDays(30).AddMinutes(2));
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("ccms_refresh=;"));

        var account = await UserAsync(userId);
        Assert.False(account.IsActive);
        Assert.NotNull(account.DeletionRequestedAt);
        Assert.Null(account.AnonymizedAt);
        foreach (var held in new[] { session, other })
        {
            using var access = await SendWithAsync(held.Access, HttpMethod.Get, "/api/me");
            Assert.Equal(HttpStatusCode.Unauthorized, access.StatusCode);
            using var renewed = await RefreshAsync(held.Refresh);
            Assert.Equal(HttpStatusCode.Unauthorized, renewed.StatusCode);
        }
        Assert.Contains(_emailService.Sent, m => m.Recipient == email && m.Subject.Contains("scheduled for deletion"));
        Assert.Equal(1, await AuditCountAsync(userId, AccountAuditEventTypes.AccountDeletionRequested));
    }

    [Fact]
    public async Task AnOwner_IsRefusedWithTheOrganizationNamed_UntilOwnershipIsTransferred()
    {
        var (userId, email) = await CreateAccountAsync();
        await AddMembershipAsync(userId, _organizationBId, "Owner");
        var session = await SignInAsync(email);

        using (var status = await SendWithAsync(session.Access, HttpMethod.Get, "/api/me/deletion"))
        {
            var body = await status.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(30, body.GetProperty("graceDays").GetInt32());
            Assert.Equal("organization_owner", body.GetProperty("blockers")[0].GetProperty("code").GetString());
        }
        using (var refused = await RequestDeletionAsync(session.Access))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            var body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal("deletion_blocked", body.GetProperty("code").GetString());
            var blocker = Assert.Single(body.GetProperty("blockers").EnumerateArray().ToArray());
            Assert.Equal("Tenant B", blocker.GetProperty("organizationName").GetString());
            Assert.Contains("Transfer ownership", blocker.GetProperty("message").GetString());
        }
        var account = await UserAsync(userId);
        Assert.True(account.IsActive);
        Assert.Null(account.DeletionRequestedAt);
        Assert.Equal(1, await AuditCountAsync(userId, AccountAuditEventTypes.AccountDeletionRefused));
        await RefreshedAsync(session.Refresh);

        await Db(db => db.OrganizationMemberships.Where(m => m.UserId == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.Role, "OrganizationAdministrator"), Ct));
        using var allowed = await RequestDeletionAsync(session.Access);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task AHandlerWithOpenComplaints_IsRefusedWithTheList_UntilTheyAreReassigned()
    {
        var (userId, email) = await CreateAccountAsync();
        await AddMembershipAsync(userId, _organizationAId, "ComplaintHandler");
        var reference = await ArrangeComplaintAsync(null, userId);
        var session = await SignInAsync(email);

        using (var refused = await RequestDeletionAsync(session.Access))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            var blocker = (await refused.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("blockers")[0];
            Assert.Equal("open_complaints", blocker.GetProperty("code").GetString());
            Assert.Equal(reference, blocker.GetProperty("complaintReferences")[0].GetString());
        }
        Assert.True((await UserAsync(userId)).IsActive);

        // A resolved complaint is no longer an open duty.
        await Db(db => db.Complaints.Where(c => c.Id == _complaintAId)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.ResolvedAt, DateTime.UtcNow), Ct));
        using var allowed = await RequestDeletionAsync(session.Access);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
    }

    [Fact]
    public async Task TheLastActivePlatformAdministrator_CanNeverBeDeleted_AndNeitherCanTheOneLeft()
    {
        var (firstId, firstEmail) = await CreateAdminAsync();
        var first = await SignInAsync(firstEmail);
        using (var refused = await RequestDeletionAsync(first.Access))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            var body = await refused.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal("last_platform_admin", body.GetProperty("blockers")[0].GetProperty("code").GetString());
        }
        Assert.True((await UserAsync(firstId)).IsActive);

        var (secondId, _) = await CreateAdminAsync();
        using (var allowed = await RequestDeletionAsync(first.Access))
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

        // The one left cannot be suspended, removed or deleted, even by the pending account's absence.
        await ActAsync(secondId, $"accounts/{secondId}/suspend", expected: HttpStatusCode.Conflict);
        await ActAsync(secondId, $"admins/{secondId}/remove", expected: HttpStatusCode.Conflict);
        var listed = await ReadAsync(secondId, HttpMethod.Get, $"/api/admin/accounts/{firstId}");
        Assert.Contains("Deletion pending", listed.GetRawText());
    }

    [Fact]
    public async Task WithinTheGracePeriod_ThePasswordCancelsTheDeletion_AndNothingElseDoes()
    {
        var (userId, email) = await CreateAccountAsync();
        await AddMembershipAsync(userId, _organizationAId, "Complainant");
        var session = await SignInAsync(email);
        using (var requested = await RequestDeletionAsync(session.Access))
            Assert.Equal(HttpStatusCode.OK, requested.StatusCode);

        // Without the password, a pending account looks like any other.
        using (var guess = await PostAsync("/api/auth/login", email, "Wrong1!pass"))
            Assert.Equal(HttpStatusCode.Unauthorized, guess.StatusCode);
        using (var guess = await CancelAsync(email, "Wrong1!pass"))
            Assert.Equal(HttpStatusCode.Unauthorized, guess.StatusCode);
        using (var pending = await PostAsync("/api/auth/login", email, AccountPassword))
        {
            Assert.Equal(HttpStatusCode.Forbidden, pending.StatusCode);
            Assert.Equal("deletion_pending",
                (await pending.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("code").GetString());
            Assert.False(pending.Headers.Contains("Set-Cookie"));
        }

        using (var cancelled = await CancelAsync(email, AccountPassword))
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        var account = await UserAsync(userId);
        Assert.True(account.IsActive);
        Assert.Null(account.DeletionRequestedAt);
        Assert.Equal(1, await AuditCountAsync(userId, AccountAuditEventTypes.AccountDeletionCancelled));
        Assert.True(await Db(db => db.OrganizationMemberships.AnyAsync(m => m.UserId == userId && m.IsActive, Ct)));
        await SignInAsync(email);
        // Nothing left to cancel: the same answer as a wrong password.
        using var again = await CancelAsync(email, AccountPassword);
        Assert.Equal(HttpStatusCode.Unauthorized, again.StatusCode);
    }

    [Fact]
    public async Task RepeatedWrongPasswords_OnAPendingAccount_LockIt()
    {
        var (_, email) = await CreateAccountAsync();
        var session = await SignInAsync(email);
        using (var requested = await RequestDeletionAsync(session.Access))
            Assert.Equal(HttpStatusCode.OK, requested.StatusCode);

        for (var attempt = 0; attempt < 5; attempt++)
            (await CancelAsync(email, "Wrong1!pass")).Dispose();
        using var locked = await CancelAsync(email, AccountPassword);
        Assert.Equal((HttpStatusCode)423, locked.StatusCode);
    }

    [Fact]
    public async Task ThePersonIsAnonymizedOnDay30_NotBefore_AndComplaintsMessagesAndAuditStay()
    {
        var (userId, email) = await CreateAccountAsync();
        await AddMembershipAsync(userId, _organizationAId, "ComplaintHandler");
        var reference = await ArrangeComplaintAsync(userId);
        await Db(async db =>
        {
            db.ComplaintMessages.Add(new ComplaintMessage
            {
                OrganizationId = _organizationAId, ComplaintId = _complaintAId, AuthorUserId = userId,
                Body = "Kept message", CreatedAt = DateTime.UtcNow
            });
            db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
            {
                OrganizationId = _organizationAId, TargetUserId = userId, TargetEmail = email,
                EventType = "MembershipRoleChanged", OccurredAt = DateTime.UtcNow
            });
            db.OrganizationInvitations.Add(new OrganizationInvitation
            {
                OrganizationId = _organizationBId, InvitedByUserId = _userId, Email = email,
                NormalizedEmail = email.ToUpperInvariant(), Role = "Member", TokenHash = new string('a', 64),
                CreatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddDays(40)
            });
            return await db.SaveChangesAsync(Ct);
        });
        var session = await SignInAsync(email);
        _clock.Freeze();
        using (var requested = await RequestDeletionAsync(session.Access))
            Assert.Equal(HttpStatusCode.OK, requested.StatusCode);
        var auditBefore = await Db(db => db.AccountAuditEvents.CountAsync(e => e.UserId == userId, Ct));

        _clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromSeconds(1));
        Assert.Equal(new AnonymizationRun(0, 0, 0), await RunDeletionAsync());
        Assert.Equal(email, (await UserAsync(userId)).Email);

        _clock.Advance(TimeSpan.FromSeconds(1));
        // Too late to cancel from this moment, whether or not the job has run yet.
        using (var late = await CancelAsync(email, AccountPassword))
            Assert.Equal(HttpStatusCode.Unauthorized, late.StatusCode);
        Assert.Equal(new AnonymizationRun(1, 0, 0), await RunDeletionAsync());
        Assert.Equal(new AnonymizationRun(0, 0, 0), await RunDeletionAsync());

        var account = await UserAsync(userId);
        Assert.Equal("Deleted user", account.FullName);
        Assert.EndsWith("@deleted.invalid", account.Email);
        Assert.Equal(account.Email, account.UserName);
        Assert.Empty(account.PasswordHash!);
        Assert.NotNull(account.AnonymizedAt);
        Assert.False(account.IsActive);
        Assert.Equal(userId, await Db(db => db.Complaints.Where(c => c.PublicReference == reference)
            .Select(c => c.SubmittedByUserId).SingleAsync(Ct)));
        Assert.True(await Db(db => db.ComplaintMessages.AnyAsync(m => m.AuthorUserId == userId && m.Body == "Kept message", Ct)));
        Assert.Equal(auditBefore + 1, await Db(db => db.AccountAuditEvents.CountAsync(e => e.UserId == userId &&
            e.EventType != AccountAuditEventTypes.SignInFailed, Ct)));
        Assert.Equal(1, await AuditCountAsync(userId, AccountAuditEventTypes.AccountAnonymized));
        Assert.True(await Db(db => db.TermsAcceptances.AnyAsync(a => a.UserId == userId, Ct)));
        Assert.False(await Db(db => db.OrganizationMemberships.AnyAsync(m => m.UserId == userId && m.IsActive, Ct)));
        Assert.False(await Db(db => db.RefreshTokens.AnyAsync(t => t.UserId == userId, Ct)));
        Assert.False(await Db(db => db.OrganizationAuditEvents.AnyAsync(e => e.TargetEmail == email, Ct)));
        Assert.False(await Db(db => db.OrganizationInvitations.AnyAsync(i => i.Email == email, Ct)));
        using var signIn = await PostAsync("/api/auth/login", email, AccountPassword);
        Assert.Equal(HttpStatusCode.Unauthorized, signIn.StatusCode);
    }

    [Fact]
    public async Task ASuspendedOrganization_HoldsTheAnonymizationUntilItIsRestored()
    {
        var (adminId, _) = await CreateAdminAsync();
        var (userId, email) = await CreateAccountAsync();
        await AddMembershipAsync(userId, _organizationAId, "Complainant");
        var session = await SignInAsync(email);
        _clock.Freeze();
        using (var requested = await RequestDeletionAsync(session.Access))
            Assert.Equal(HttpStatusCode.OK, requested.StatusCode);
        await ActAsync(adminId, $"organizations/{_organizationAId}/suspend");

        _clock.Advance(TimeSpan.FromDays(45));
        Assert.Equal(new AnonymizationRun(0, 1, 0), await RunDeletionAsync());
        Assert.Equal(email, (await UserAsync(userId)).Email);
        Assert.Equal(1, await AuditCountAsync(userId, AccountAuditEventTypes.AccountAnonymizationSkipped));

        await ActAsync(adminId, $"organizations/{_organizationAId}/restore");
        Assert.Equal(new AnonymizationRun(1, 0, 0), await RunDeletionAsync());
        Assert.Equal("Deleted user", (await UserAsync(userId)).FullName);
    }

    [Fact]
    public async Task AComplaintThatCameBackDuringTheGracePeriod_IsUnassignedWithAHistoryRecord()
    {
        var (userId, email) = await CreateAccountAsync();
        await AddMembershipAsync(userId, _organizationAId, "ComplaintHandler");
        var session = await SignInAsync(email);
        _clock.Freeze();
        using (var requested = await RequestDeletionAsync(session.Access))
            Assert.Equal(HttpStatusCode.OK, requested.StatusCode);
        await ArrangeComplaintAsync(null, userId);

        _clock.Advance(TimeSpan.FromDays(30));
        Assert.Equal(new AnonymizationRun(1, 0, 0), await RunDeletionAsync());
        Assert.Null(await Db(db => db.Complaints.Where(c => c.Id == _complaintAId).Select(c => c.AssignedToUserId).SingleAsync(Ct)));
        Assert.True(await Db(db => db.ComplaintAssignmentHistory.AnyAsync(
            h => h.PreviousAssigneeUserId == userId && h.AssignedToUserId == null, Ct)));
    }

    [Fact]
    public async Task OneAccountsDeletion_LeavesEveryOtherAccountAlone()
    {
        var (userId, email) = await CreateAccountAsync();
        var (otherId, otherEmail) = await CreateAccountAsync();
        var session = await SignInAsync(email);
        var other = await SignInAsync(otherEmail);
        _clock.Freeze();
        using (var requested = await RequestDeletionAsync(session.Access))
            Assert.Equal(HttpStatusCode.OK, requested.StatusCode);
        await RefreshedAsync(other.Refresh);

        _clock.Advance(TimeSpan.FromDays(31));
        await RunDeletionAsync();
        Assert.Equal(otherEmail, (await UserAsync(otherId)).Email);
        Assert.True((await UserAsync(otherId)).IsActive);
        Assert.NotNull((await UserAsync(userId)).AnonymizedAt);
    }

    private async Task<AnonymizationRun> RunDeletionAsync()
    {
        using var scope = Factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IAccountDeletionService>().AnonymizeDueAsync(Ct);
    }

    private Task AddMembershipAsync(int userId, int organizationId, string role) => Db(async db =>
    {
        db.OrganizationMemberships.Add(new() { OrganizationId = organizationId, UserId = userId, Role = role, IsActive = true });
        return await db.SaveChangesAsync(Ct);
    });

    private Task<int> AuditCountAsync(int userId, string eventType) =>
        Db(db => db.AccountAuditEvents.CountAsync(e => e.UserId == userId && e.EventType == eventType, Ct));

    private async Task<HttpResponseMessage> SendWithAsync(string access, HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await Client.SendAsync(request, Ct);
    }

    private Task<HttpResponseMessage> RequestDeletionAsync(string access, string password = AccountPassword) =>
        SendWithAsync(access, HttpMethod.Post, "/api/me/deletion", new { currentPassword = password });

    private Task<HttpResponseMessage> PostAsync(string path, string email, string password) =>
        Client.PostAsJsonAsync(path, new { email, password }, Ct);

    private Task<HttpResponseMessage> CancelAsync(string email, string password) =>
        PostAsync("/api/auth/cancel-deletion", email, password);
}

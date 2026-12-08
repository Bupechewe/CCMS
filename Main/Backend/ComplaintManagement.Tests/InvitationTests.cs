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

[Collection(SqlServerCollection.Name)]
public sealed class InvitationTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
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
            acceptedTerms = "platform:1", confirmPassword = password, invitationToken = token
        });
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);

        using var registered = await Client.PostAsJsonAsync("/api/auth/register", new
        {
            email, fullName = "New Invitee", password,
            acceptedTerms = "platform:1", confirmPassword = password, invitationToken = token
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
}

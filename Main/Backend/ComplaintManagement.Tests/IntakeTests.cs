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
public sealed class IntakeTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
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
    public async Task Anonymous_Intake_Enforces_Policy_And_Credential_And_Provides_A_Public_Mailbox()
    {
        var portal = $"/api/public/organizations/{_organizationASlug}";
        var submission = new { acceptedTerms = "platform:1", submissionMode = "anonymous", subject = "Anonymous issue", description = "Please investigate." };
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Client.PostAsJsonAsync(portal + "/complaints", submission)).StatusCode);

        await SetPolicy(true);
        using var options = await Client.GetFromJsonAsync<JsonDocument>(portal + "/submission-options");
        Assert.True(options!.RootElement.GetProperty("allowAnonymousSubmissions").GetBoolean());
        Assert.False(options.RootElement.GetProperty("allowGuestSubmissions").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Client.PostAsJsonAsync(portal + "/complaints", new
            {
                submission.acceptedTerms, submission.submissionMode, submission.subject, submission.description, guestEmail = "person@example.invalid"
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
    public async Task Guest_Submission_Is_Disabled_By_Default()
    {
        var response = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { acceptedTerms = "platform:1", subject = "Guest issue", description = "A guest complaint.", guestName = "Guest User", guestEmail = "guest@example.com" });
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
        { acceptedTerms = "platform:1", subject = "Public portal issue", description = "The service is unavailable.", guestName = "Guest User", guestEmail = "guest@example.com" });
        var second = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { acceptedTerms = "platform:1", subject = "Second public issue", description = "The service is unavailable.", guestName = "Guest User", guestEmail = "guest@example.com" });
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
        { acceptedTerms = "platform:1", subject = "Guest issue", description = "A guest complaint.", guestName = "Guest User", guestEmail = "not-an-email" });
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
        { acceptedTerms = "platform:1", subject = "Guest access test", description = "Private guest complaint.", guestName = "Guest User", guestEmail = "guest-access@example.com" });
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
    public async Task Guest_Can_Track_Complaint_With_Token_But_Not_Reference_Alone()
    {
        using (var enable = AuthorizedRequest(HttpMethod.Put, $"/api/organizations/{_organizationAId}/complaint-submission-settings"))
        {
            enable.Content = JsonContent.Create(new { allowRegisteredSubmissions = true, allowGuestSubmissions = true });
            Assert.Equal(HttpStatusCode.OK, (await Client.SendAsync(enable)).StatusCode);
        }
        var created = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints", new
        { acceptedTerms = "platform:1", subject = "Trackable guest complaint", description = "Track securely.", guestName = "Guest User", guestEmail = "tracking@example.com" });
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
        { acceptedTerms = "platform:1", subject = "Token validation", description = "Test invalid token.", guestName = "Guest User", guestEmail = "invalid-token@example.com" });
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
        { acceptedTerms = "platform:1", subject = "Revocation test", description = "Revoke access.", guestName = "Guest User", guestEmail = "revoke@example.com" });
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
        { acceptedTerms = "platform:1", subject = "Expired access", description = "Expiry check.", guestName = "Guest User", guestEmail = "expired@example.com" });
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
        request.Content = JsonContent.Create(new { acceptedTerms = "platform:1", subject = "Registered portal issue", description = "Submitted by an authenticated account." });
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
            publicRequest.Content = JsonContent.Create(new { acceptedTerms = "platform:1", subject = "Blocked", description = "Should not be accepted." });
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
        { acceptedTerms = "platform:1", subject = "Inactive tenant", description = "Must not be accepted.", guestName = "Guest", guestEmail = "guest@example.com" });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}

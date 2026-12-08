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
public sealed class CommunicationAndActivityTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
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
            new { acceptedTerms = "platform:1", subject = "Follow-up case", description = "Evidence for an issue.", guestName = "Test guest", guestEmail = "guest@example.invalid" });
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
        { acceptedTerms = "platform:1", subject = "Guest communication", description = "Please investigate.", guestName = "Guest Person", guestEmail = "guest-message@example.com" });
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
}

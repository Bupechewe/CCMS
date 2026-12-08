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
public sealed class ComplaintLifecycleTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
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
    public async Task ComplaintJourney_RegisteredIntake_TracksAssignedHandlersResolution()
    {
        var submitter = await CreateConfirmedUserAsync("journey-submitter@example.invalid");
        var handler = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        var legacyReader = await CreateMemberAsync("Member", _organizationAId);

        using var portalSubmission = AuthorizedRequestAs(submitter, HttpMethod.Post,
            $"/api/public/organizations/{_organizationASlug}/complaints");
        portalSubmission.Content = JsonContent.Create(new { acceptedTerms = "platform:1", subject = "Public case", description = "Please investigate." });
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
        // A handler who asked for deletion while the complaint was closed does not get it back.
        var leaving = await CreateMemberAsync("ComplaintHandler", _organizationAId);
        await WithDbAsync(async db =>
        {
            (await db.Users.SingleAsync(u => u.Id == leaving.UserId)).DeletionRequestedAt = DateTime.UtcNow;
            (await db.Complaints.SingleAsync(c => c.Id == _complaintAId)).AssignedToUserId = leaving.UserId;
            return await db.SaveChangesAsync();
        });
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
        Assert.Null(updated.AssignedToUserId);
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
}

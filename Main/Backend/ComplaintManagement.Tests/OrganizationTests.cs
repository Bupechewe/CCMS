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
public sealed class OrganizationTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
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
            HttpStatusCode.Created, new { acceptedTerms = "platform:1", subject = "Test portal case", description = "Submitted after publication." });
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
        // Rolling back runs every later migration's Down, however many there are.
        Assert.Equal(db.Database.GetMigrations().Where(m => string.CompareOrdinal(m, previous) > 0),
            await db.Database.GetPendingMigrationsAsync());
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

        var migration = new ComplaintManagement.Infrastructure.Migrations.LinkLegacySubmittedComplaintsToWorkflow();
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
}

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
public sealed class ReportingTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    // Reports count days in the reporting zone (Africa/Lusaka, UTC+2, no DST).
    private static DateOnly ReportingToday() =>
        DateOnly.FromDateTime(DateTime.UtcNow.AddHours(2));

    [Fact]
    public async Task BE13_Reporting_SlaPerformance_Enforces_Cohort_And_Tenant()
    {
        var today = ReportingToday();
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

        var today = ReportingToday();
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
        var today = ReportingToday();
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
        var today = day.AddDays(1);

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

        var today = ReportingToday();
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
}

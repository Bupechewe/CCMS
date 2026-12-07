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
public sealed class SlaTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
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
                ComplaintManagement.Api.HostedServices.SlaEscalationWorker>(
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
                ComplaintManagement.Api.HostedServices.SlaEscalationWorker>(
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
                ComplaintManagement.Api.HostedServices.SlaEscalationWorker>(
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
                ComplaintManagement.Api.HostedServices.SlaEscalationWorker>(
                    Factory.Services);

        var secondWorker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.HostedServices.SlaEscalationWorker>(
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
                ComplaintManagement.Api.HostedServices.SlaEscalationWorker>(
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
                ComplaintManagement.Api.HostedServices.NotificationDeliveryWorker>(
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
                ComplaintManagement.Api.HostedServices.SlaEscalationWorker>(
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
}

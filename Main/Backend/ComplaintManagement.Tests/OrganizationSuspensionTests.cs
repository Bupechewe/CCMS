using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ComplaintManagement.Api.HostedServices;
using ComplaintManagement.Application.Services.Accounts;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ComplaintManagement.Tests;

[Collection(SqlServerCollection.Name)]
public sealed class OrganizationSuspensionTests(SqlServerFixture sqlServer) : PlatformTestBase(sqlServer)
{
    private async Task<int> SuspendAsync(string reason = "Under investigation")
    {
        var (adminId, _) = await CreateAdminAsync();
        await ActAsync(adminId, $"organizations/{_organizationAId}/suspend", reason);
        return adminId;
    }

    [Fact]
    public async Task Staff_AreBlocked_WithAReason_AndOthersLearnNothing()
    {
        var adminId = await SuspendAsync();
        var root = $"/api/organizations/{_organizationAId}";

        foreach (var path in new[] { root, root + "/work-queue", $"{root}/complaints/{_complaintAId}" })
        {
            var refused = await ReadAsync(_userId, HttpMethod.Get, path, expected: HttpStatusCode.Forbidden);
            Assert.Equal("organization_suspended", refused.GetProperty("code").GetString());
        }

        var stranger = await CreateOutsiderAsync();
        var other = await ReadAsync(stranger, HttpMethod.Get, root + "/work-queue", expected: HttpStatusCode.Forbidden);
        Assert.DoesNotContain("organization_suspended", other.GetRawText());

        var me = await ReadAsync(_userId, HttpMethod.Get, "/api/me");
        Assert.Empty(me.GetProperty("memberships").EnumerateArray());
        Assert.Equal(_organizationAId, me.GetProperty("suspendedOrganizations")[0].GetProperty("id").GetInt32());

        var record = await Db(db => db.AccountAuditEvents.SingleAsync(
            a => a.EventType == AccountAuditEventTypes.OrganizationSuspended, Ct));
        Assert.Equal((_organizationAId, adminId, "Under investigation"),
            (record.OrganizationId, record.ActorUserId, record.Reason));

        await ActAsync(adminId, $"organizations/{_organizationAId}/restore", "Resolved");
        await ReadAsync(_userId, HttpMethod.Get, root + "/work-queue");
    }

    [Fact]
    public async Task NewComplaintsAndMessagesAreRefused_ButTrackingCanStillBeRead()
    {
        var complainant = await CreateOutsiderAsync();
        var reference = await ArrangeComplaintAsync(complainant);
        await Db(db => db.Organizations.Where(o => o.Id == _organizationAId)
            .ExecuteUpdateAsync(s => s.SetProperty(o => o.AllowGuestSubmissions, true), Ct));
        var open = await ReadAsync(complainant, HttpMethod.Get, $"/api/public/complaints/{reference}/timeline");
        Assert.False(open.GetProperty("readOnly").GetBoolean());

        await SuspendAsync();

        var timeline = await ReadAsync(complainant, HttpMethod.Get, $"/api/public/complaints/{reference}/timeline");
        Assert.True(timeline.GetProperty("readOnly").GetBoolean());
        await ReadAsync(complainant, HttpMethod.Get, $"/api/public/complaints/{reference}/messages");

        var message = await ReadAsync(complainant, HttpMethod.Post, $"/api/public/complaints/{reference}/messages",
            new { body = "Anyone there?" }, HttpStatusCode.Forbidden);
        Assert.Equal("organization_suspended", message.GetProperty("code").GetString());
        using (var upload = AuthorizedRequestAs(complainant, HttpMethod.Post, $"/api/public/complaints/{reference}/attachments"))
        {
            var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent("%PDF-1.4 test"u8.ToArray()), "file", "note.pdf");
            upload.Content = form;
            using var response = await Client.SendAsync(upload, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        using var submitted = await Client.PostAsJsonAsync($"/api/public/organizations/{_organizationASlug}/complaints",
            new { acceptedTerms = "platform:1", subject = "New issue", description = "Something happened.", guestName = "Guest", guestEmail = "guest@example.com" }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, submitted.StatusCode);
        Assert.False(await Db(db => db.ComplaintMessages.AnyAsync(m => m.ComplaintId == _complaintAId, Ct)));
        Assert.Equal(2, await Db(db => db.Complaints.CountAsync(Ct)));
    }

    [Fact]
    public async Task StaffEmails_Wait_WhileTheComplainantsStillGo()
    {
        var complainant = await CreateOutsiderAsync();
        await ArrangeComplaintAsync(complainant);
        await Db(async db =>
        {
            foreach (var (recipient, key) in new[] { (_userId, "staff"), (complainant, "complainant") })
                db.NotificationOutboxMessages.Add(new NotificationOutboxMessage
                {
                    OrganizationId = _organizationAId, ComplaintId = _complaintAId, RecipientUserId = recipient,
                    EventType = ComplaintManagement.Application.Services.Notifications.NotificationEvents.StatusChanged, DeduplicationKey = key, NextAttemptAt = DateTime.UtcNow.AddMinutes(-1)
                });
            return await db.SaveChangesAsync(Ct);
        });
        var adminId = await SuspendAsync();

        await DeliverAsync();

        var staff = await Db(db => db.NotificationOutboxMessages.SingleAsync(n => n.DeduplicationKey == "staff", Ct));
        Assert.Equal((null, null, 0), (staff.SentAt, staff.FailedAt, staff.AttemptCount));
        Assert.DoesNotContain(_emailService.Sent, m => m.Recipient.StartsWith("tenant-test-", StringComparison.Ordinal));
        Assert.Contains(_emailService.Sent, m => m.Recipient.StartsWith("person-", StringComparison.Ordinal));

        await ActAsync(adminId, $"organizations/{_organizationAId}/restore", "Resolved");
        await DeliverAsync();
        Assert.Contains(_emailService.Sent, m => m.Recipient.StartsWith("tenant-test-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeadlineAlerts_Wait_UntilTheOrganizationIsRestored()
    {
        await Db(async db =>
        {
            var policy = new OrganizationSlaPolicy
            {
                OrganizationId = _organizationAId, IsActive = true, ResponseTargetMinutes = 60, ResolutionTargetMinutes = 120
            };
            db.OrganizationSlaPolicies.Add(policy);
            await db.SaveChangesAsync(Ct);
            var started = DateTime.UtcNow.AddHours(-4);
            db.ComplaintSlas.Add(new ComplaintSla
            {
                OrganizationId = _organizationAId, ComplaintId = _complaintAId, PolicyId = policy.Id, CycleNumber = 1,
                ResponseTargetMinutes = 60, ResolutionTargetMinutes = 120, StartedAt = started,
                ResponseDueAt = started.AddMinutes(60), ResolutionDueAt = started.AddMinutes(120)
            });
            return await db.SaveChangesAsync(Ct);
        });
        var adminId = await SuspendAsync();
        var worker = ActivatorUtilities.CreateInstance<SlaEscalationWorker>(Factory.Services);

        await worker.ProcessPendingOnceAsync(Ct);
        Assert.False(await Db(db => db.ComplaintSlaEscalations.AnyAsync(Ct)));

        await ActAsync(adminId, $"organizations/{_organizationAId}/restore", "Resolved");
        await worker.ProcessPendingOnceAsync(Ct);
        Assert.Equal(2, await Db(db => db.ComplaintSlaEscalations.CountAsync(Ct)));
    }

    [Fact]
    public async Task ScheduledDeletion_Pauses_AndThePreviewCountsWhatIsDue()
    {
        await Db(async db =>
        {
            var organization = await db.Organizations.SingleAsync(o => o.Id == _organizationAId, Ct);
            organization.AnonymousRetentionDays = 30;
            var complaint = await db.Complaints.SingleAsync(c => c.Id == _complaintAId, Ct);
            complaint.IsAnonymous = true;
            complaint.SubmittedAt = DateTime.UtcNow.AddDays(-31);
            db.ComplaintAttachments.Add(new ComplaintAttachment
            {
                OrganizationId = _organizationAId, ComplaintId = _complaintAId, StorageKey = Guid.NewGuid().ToString("N"),
                OriginalFileName = "evidence.pdf", ContentType = "application/pdf", SizeBytes = 10, CreatedAt = DateTime.UtcNow
            });
            return await db.SaveChangesAsync(Ct);
        });
        var adminId = await SuspendAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintManagement.Application.Interfaces.IApplicationDbContext>();
            Assert.Equal(0, await AnonymousComplaintRetentionWorker.PurgeBatchAsync(db, Ct));
        }

        Assert.Null((await Db(db => db.Complaints.SingleAsync(c => c.Id == _complaintAId, Ct))).AnonymousContentPurgedAt);

        // The cleanup jobs are switched off in tests, so the counting is checked on the service directly.
        using (var scope = Factory.Services.CreateScope())
        {
            var queries = scope.ServiceProvider.GetRequiredService<ComplaintManagement.Application.Services.Platform.IPlatformQueryService>();
            var preview = await queries.RestorePreviewAsync(_organizationAId, DateTime.UtcNow, DateTime.UtcNow.AddDays(-30), Ct);
            var counts = Assert.IsType<ComplaintManagement.Application.DTOs.Responses.RestorePreview>(preview.Value);
            Assert.Equal((1, 1), (counts.AnonymousComplaints, counts.AttachmentFiles));
        }

        await ActAsync(adminId, $"organizations/{_organizationAId}/restore", "Resolved");
        using var after = Factory.Services.CreateScope();
        var restored = after.ServiceProvider.GetRequiredService<ComplaintManagement.Application.Interfaces.IApplicationDbContext>();
        Assert.Equal(1, await AnonymousComplaintRetentionWorker.PurgeBatchAsync(restored, Ct));
    }

    [Fact]
    public async Task DeletedFiles_AreKeptWhileTheOrganizationIsSuspended()
    {
        await Db(async db =>
        {
            db.ComplaintAttachments.Add(new ComplaintAttachment
            {
                OrganizationId = _organizationAId, ComplaintId = _complaintAId, StorageKey = Guid.NewGuid().ToString("N"),
                OriginalFileName = "old.pdf", ContentType = "application/pdf", SizeBytes = 10,
                CreatedAt = DateTime.UtcNow.AddDays(-90), DeletedAt = DateTime.UtcNow.AddDays(-60)
            });
            return await db.SaveChangesAsync(Ct);
        });
        await SuspendAsync();
        var worker = new AttachmentRetentionWorker(
            Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AttachmentRetentionWorker>.Instance,
            Microsoft.Extensions.Options.Options.Create(
                new ComplaintManagement.Infrastructure.Attachments.AttachmentStorageOptions { RetentionDays = 30, PurgeIntervalHours = 1 }));

        Assert.Equal((0, 0), await worker.PurgeExpiredAsync(Ct));
        Assert.NotNull((await Db(db => db.ComplaintAttachments.SingleAsync(Ct))).StorageKey);
    }

    [Theory]
    [InlineData("account")]
    [InlineData("reuse")]
    [InlineData("organization")]
    public async Task LiveConnections_AreDroppedOrCutOff(string cause)
    {
        var (adminId, _) = await CreateAdminAsync();
        var (userId, email) = await CreateAccountAsync();
        await Db(async db =>
        {
            db.OrganizationMemberships.Add(new OrganizationMembership
            {
                OrganizationId = _organizationAId, UserId = userId, Role = "OrganizationAdministrator", IsActive = true
            });
            return await db.SaveChangesAsync(Ct);
        });
        var session = await SignInAsync(email);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var received = 0;
        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(Factory.Server.BaseAddress, "api/hubs/live"), options =>
            {
                options.Transports = HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = _ => Factory.Server.CreateHandler();
                options.AccessTokenProvider = () => Task.FromResult<string?>(session.Access);
            })
            .Build();
        connection.On<JsonElement>("queueChanged", _ => Interlocked.Increment(ref received));
        connection.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };
        await connection.StartAsync(Ct);
        await connection.InvokeAsync("JoinQueue", _organizationAId, Ct);

        if (cause == "account")
            await ActAsync(adminId, $"accounts/{userId}/suspend");
        else if (cause == "organization")
            await ActAsync(adminId, $"organizations/{_organizationAId}/suspend");
        else
        {
            await RefreshedAsync(session.Refresh);
            using var reuse = await RefreshAsync(session.Refresh);
            Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);
        }

        if (cause == "organization")
        {
            // The person stays signed in, but may no longer follow the organization's queue.
            await Assert.ThrowsAsync<HubException>(() => connection.InvokeAsync("JoinQueue", _organizationAId, Ct));
        }
        else
        {
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        }
    }
}

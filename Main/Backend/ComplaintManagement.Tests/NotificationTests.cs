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
public sealed class NotificationTests(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    [Fact]
    public async Task BE11_Worker_Sends_And_Recovers_Expired_Lease()
    {
        long messageId;
        string recipientEmail;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            recipientEmail = (await db.Users
                .Where(u => u.Id == _userId)
                .Select(u => u.Email)
                .SingleAsync())!;

            var message = new NotificationOutboxMessage
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                RecipientUserId = _userId,
                EventType = "ComplaintAssigned",
                DeduplicationKey = $"be11-expired-{Guid.NewGuid():N}",
                CreatedAt = DateTime.UtcNow.AddMinutes(-10),
                NextAttemptAt = DateTime.UtcNow.AddMinutes(-10),
                AttemptCount = 1,
                LeaseToken = Guid.NewGuid(),
                LeaseExpiresAt = DateTime.UtcNow.AddMinutes(-5)
            };

            db.NotificationOutboxMessages.Add(message);
            await db.SaveChangesAsync();
            messageId = message.Id;
        }

        var worker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.HostedServices.NotificationDeliveryWorker>(
                    Factory.Services);

        await worker.ProcessPendingOnceAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var message = await db.NotificationOutboxMessages
                .AsNoTracking()
                .SingleAsync(n => n.Id == messageId);

            Assert.NotNull(message.SentAt);
            Assert.Null(message.FailedAt);
            Assert.Null(message.LeaseToken);
            Assert.Null(message.LeaseExpiresAt);
            Assert.Equal(2, message.AttemptCount);
        }

        Assert.Equal(1, _emailService.SuccessfulSendCount);
        Assert.Equal(recipientEmail, _emailService.LastRecipient);

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var description = await db.Complaints
                .Where(c => c.Id == _complaintAId)
                .Select(c => c.Description)
                .SingleAsync();

            Assert.DoesNotContain(description, _emailService.LastHtmlBody);
        }

        // Completed messages must never be sent again.
        await worker.ProcessPendingOnceAsync();
        Assert.Equal(1, _emailService.SuccessfulSendCount);
    }

    [Fact]
    public async Task BE11_Worker_Retries_And_Records_Terminal_Failure()
    {
        long retryId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var message = new NotificationOutboxMessage
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                RecipientUserId = _userId,
                EventType = "ComplaintAssigned",
                DeduplicationKey = $"be11-retry-{Guid.NewGuid():N}",
                CreatedAt = DateTime.UtcNow.AddMinutes(-1),
                NextAttemptAt = DateTime.UtcNow.AddSeconds(-1)
            };

            db.NotificationOutboxMessages.Add(message);
            await db.SaveChangesAsync();
            retryId = message.Id;
        }

        var worker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.HostedServices.NotificationDeliveryWorker>(
                    Factory.Services);

        _emailService.FailNextSends = 1;
        await worker.ProcessPendingOnceAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var message = await db.NotificationOutboxMessages.AsNoTracking()
                .SingleAsync(n => n.Id == retryId);

            Assert.Equal(1, message.AttemptCount);
            Assert.Null(message.SentAt);
            Assert.Null(message.FailedAt);
            Assert.Equal("DeliveryFailed", message.LastErrorCode);
            Assert.Null(message.LeaseToken);
            Assert.True(message.NextAttemptAt > DateTime.UtcNow);
        }

        // A second delivery attempt succeeds after its retry becomes due.
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            await db.NotificationOutboxMessages
                .Where(n => n.Id == retryId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.NextAttemptAt,
                        DateTime.UtcNow.AddSeconds(-1)));
        }

        await worker.ProcessPendingOnceAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var message = await db.NotificationOutboxMessages.AsNoTracking()
                .SingleAsync(n => n.Id == retryId);

            Assert.Equal(2, message.AttemptCount);
            Assert.NotNull(message.SentAt);
            Assert.Null(message.FailedAt);
            Assert.Null(message.LastErrorCode);
        }

        Assert.Equal(1, _emailService.SuccessfulSendCount);

        // A failure on the fifth attempt must become terminal.
        long exhaustedId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

            var message = new NotificationOutboxMessage
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                RecipientUserId = _userId,
                EventType = "ComplaintStatusChanged",
                DeduplicationKey = $"be11-exhausted-{Guid.NewGuid():N}",
                CreatedAt = DateTime.UtcNow.AddHours(-1),
                NextAttemptAt = DateTime.UtcNow.AddSeconds(-1),
                AttemptCount = 4
            };

            db.NotificationOutboxMessages.Add(message);
            await db.SaveChangesAsync();
            exhaustedId = message.Id;
        }

        _emailService.FailNextSends = 1;
        await worker.ProcessPendingOnceAsync();

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var message = await db.NotificationOutboxMessages.AsNoTracking()
                .SingleAsync(n => n.Id == exhaustedId);

            Assert.Equal(5, message.AttemptCount);
            Assert.Null(message.SentAt);
            Assert.NotNull(message.FailedAt);
            Assert.Equal(
                "DeliveryAttemptsExhausted", message.LastErrorCode);
            Assert.Null(message.LeaseToken);
        }

        await worker.ProcessPendingOnceAsync();
        Assert.Equal(1, _emailService.SuccessfulSendCount);
    }

    [Fact]
    public async Task BE11_Worker_Suppresses_Ineligible_Recipients_And_Unsupported_Events()
    {
        var foreignMember = await CreateMemberAsync(
            "ComplaintHandler", _organizationBId);

        long ineligibleId;
        long unsupportedId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();
            var now = DateTime.UtcNow;

            var ineligible = new NotificationOutboxMessage
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                RecipientUserId = foreignMember.UserId,
                EventType = "ComplaintAssigned",
                DeduplicationKey = $"be11-ineligible-{Guid.NewGuid():N}",
                CreatedAt = now,
                NextAttemptAt = now.AddSeconds(-1)
            };

            var unsupported = new NotificationOutboxMessage
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                RecipientUserId = _userId,
                EventType = "UnknownEvent",
                DeduplicationKey = $"be11-unsupported-{Guid.NewGuid():N}",
                CreatedAt = now,
                NextAttemptAt = now.AddSeconds(-1)
            };

            db.NotificationOutboxMessages.AddRange(
                ineligible, unsupported);
            await db.SaveChangesAsync();

            ineligibleId = ineligible.Id;
            unsupportedId = unsupported.Id;
        }

        var worker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.HostedServices.NotificationDeliveryWorker>(
                    Factory.Services);

        await worker.ProcessPendingOnceAsync();

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var ineligibleResult = await verifyDb.NotificationOutboxMessages
            .AsNoTracking().SingleAsync(n => n.Id == ineligibleId);

        var unsupportedResult = await verifyDb.NotificationOutboxMessages
            .AsNoTracking().SingleAsync(n => n.Id == unsupportedId);

        Assert.Equal(
            "RecipientIneligible", ineligibleResult.LastErrorCode);
        Assert.Equal(
            "UnsupportedEvent", unsupportedResult.LastErrorCode);

        Assert.NotNull(ineligibleResult.FailedAt);
        Assert.NotNull(unsupportedResult.FailedAt);
        Assert.Null(ineligibleResult.SentAt);
        Assert.Null(unsupportedResult.SentAt);
        Assert.Equal(0, _emailService.SuccessfulSendCount);
    }

    [Fact]
    public async Task BE11_Inbox_Lists_Paginates_And_Marks_Read()
    {
        long[] notificationIds;

        using (var setupScope = Factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var now = DateTime.UtcNow;

            for (var i = 0; i < 3; i++)
            {
                db.InAppNotifications.Add(new InAppNotification
                {
                    OrganizationId = _organizationAId,
                    ComplaintId = _complaintAId,
                    RecipientUserId = _userId,
                    EventType = "ComplaintAssigned",
                    DeduplicationKey =
                        $"be11:inbox:{Guid.NewGuid():N}",
                    CreatedAt = now.AddMinutes(i)
                });
            }

            await db.SaveChangesAsync();

            notificationIds = await db.InAppNotifications
                .Where(n =>
                    n.OrganizationId == _organizationAId &&
                    n.RecipientUserId == _userId)
                .OrderByDescending(n => n.Id)
                .Select(n => n.Id)
                .ToArrayAsync();

            Assert.Equal(3, notificationIds.Length);
        }

        var endpoint =
            $"/api/organizations/{_organizationAId}/notifications";

        using (var request = AuthorizedRequest(
            HttpMethod.Get, endpoint + "?limit=2"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            var root = json.RootElement;
            var items = root.GetProperty("items")
                .EnumerateArray().ToList();

            Assert.Equal(2, items.Count);
            Assert.True(root.GetProperty("hasMore").GetBoolean());

            Assert.Equal(notificationIds[0],
                items[0].GetProperty("id").GetInt64());

            Assert.Equal(notificationIds[1],
                items[1].GetProperty("id").GetInt64());

            Assert.Equal(notificationIds[1],
                root.GetProperty("nextBeforeId").GetInt64());

            Assert.False(items[0].TryGetProperty(
                "recipientUserId", out _));

            Assert.False(items[0].TryGetProperty(
                "deduplicationKey", out _));
        }

        using (var request = AuthorizedRequest(
            HttpMethod.Get,
            endpoint + $"?limit=2&beforeId={notificationIds[1]}"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            var items = json.RootElement.GetProperty("items")
                .EnumerateArray().ToList();

            var item = Assert.Single(items);

            Assert.Equal(notificationIds[2],
                item.GetProperty("id").GetInt64());

            Assert.False(json.RootElement
                .GetProperty("hasMore").GetBoolean());
        }

        using (var request = AuthorizedRequest(
            HttpMethod.Get, endpoint + "/unread-count"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.Equal(3, json.RootElement
                .GetProperty("unreadCount").GetInt32());
        }

        var markReadUrl =
            endpoint + $"/{notificationIds[0]}/read";

        DateTime firstReadAt;

        using (var request = AuthorizedRequest(
            HttpMethod.Patch, markReadUrl))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            firstReadAt = json.RootElement
                .GetProperty("readAt").GetDateTime();
        }

        // Repeated requests must preserve the original read time.
        using (var request = AuthorizedRequest(
            HttpMethod.Patch, markReadUrl))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.Equal(firstReadAt,
                json.RootElement.GetProperty("readAt").GetDateTime());
        }

        using (var request = AuthorizedRequest(
            HttpMethod.Get, endpoint + "?unreadOnly=true"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.Equal(2, json.RootElement
                .GetProperty("items").GetArrayLength());
        }

        using (var request = AuthorizedRequest(
            HttpMethod.Get, endpoint + "/unread-count"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.Equal(2, json.RootElement
                .GetProperty("unreadCount").GetInt32());
        }

        using (var invalidRequest = AuthorizedRequest(
            HttpMethod.Get, endpoint + "?limit=101"))
        using (var response = await Client.SendAsync(invalidRequest))
        {
            Assert.Equal(
                HttpStatusCode.BadRequest, response.StatusCode);
        }

        using (var invalidCursor = AuthorizedRequest(
            HttpMethod.Get, endpoint + "?beforeId=-1"))
        using (var response = await Client.SendAsync(invalidCursor))
        {
            Assert.Equal(
                HttpStatusCode.BadRequest, response.StatusCode);
        }
    }

    [Fact]
    public async Task BE11_Inbox_Enforces_Tenant_And_Recipient_Isolation()
    {
        var handler = await CreateMemberAsync(
            "ComplaintHandler", _organizationAId);

        long notificationId;

        using (var setupScope = Factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var notification = new InAppNotification
            {
                OrganizationId = _organizationAId,
                ComplaintId = _complaintAId,
                RecipientUserId = _userId,
                EventType = "ComplaintSubmitted",
                DeduplicationKey =
                    $"be11:isolated:{Guid.NewGuid():N}",
                CreatedAt = DateTime.UtcNow
            };

            db.InAppNotifications.Add(notification);
            await db.SaveChangesAsync();

            notificationId = notification.Id;
        }

        var endpoint =
            $"/api/organizations/{_organizationAId}/notifications";

        using (var request = AuthorizedRequestAs(
            handler.UserId, HttpMethod.Get, endpoint))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.Empty(json.RootElement
                .GetProperty("items").EnumerateArray());
        }

        using (var request = AuthorizedRequestAs(
            handler.UserId,
            HttpMethod.Patch,
            endpoint + $"/{notificationId}/read"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.NotFound,
                response.StatusCode);
        }

        using (var request = AuthorizedRequestAs(
            handler.UserId,
            HttpMethod.Get,
            $"/api/organizations/{_organizationBId}/notifications"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.Forbidden,
                response.StatusCode);
        }

        using (var request = AuthorizedRequestAs(
            handler.UserId,
            HttpMethod.Get,
            $"/api/organizations/{_organizationBId}/notifications/unread-count"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.Forbidden,
                response.StatusCode);
        }

        using var anonymousResponse =
            await Client.GetAsync(endpoint);

        Assert.Equal(HttpStatusCode.Unauthorized,
            anonymousResponse.StatusCode);

        using var verifyScope = Factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var saved = await verifyDb.InAppNotifications
            .AsNoTracking()
            .SingleAsync(n => n.Id == notificationId);

        Assert.Null(saved.ReadAt);
    }

    [Fact]
    public async Task BE11_SlaChannels_Defaults_Create_Both_Notifications()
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
        Assert.All(escalations,
            e => Assert.NotNull(e.NotificationQueuedAt));

        var emails = await verifyDb.NotificationOutboxMessages
            .AsNoTracking()
            .Where(n =>
                n.ComplaintId == _complaintAId &&
                (n.EventType == "SlaResponseOverdue" ||
                 n.EventType == "SlaResolutionOverdue"))
            .ToListAsync();

        var inApp = await verifyDb.InAppNotifications
            .AsNoTracking()
            .Where(n =>
                n.ComplaintId == _complaintAId &&
                (n.EventType == "SlaResponseOverdue" ||
                 n.EventType == "SlaResolutionOverdue"))
            .ToListAsync();

        Assert.Equal(2, emails.Count);
        Assert.Equal(2, inApp.Count);

        Assert.All(emails,
            n => Assert.Equal(_userId, n.RecipientUserId));
        Assert.All(inApp,
            n => Assert.Equal(_userId, n.RecipientUserId));

        Assert.Equal(
            emails.Select(n => n.DeduplicationKey)
                .OrderBy(k => k),
            inApp.Select(n => n.DeduplicationKey)
                .OrderBy(k => k));
    }

    [Fact]
    public async Task BE11_SlaChannels_Both_Disabled_Still_Record_Breaches()
    {
        long cycleId;

        using (var setupScope = Factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            db.UserNotificationPreferences.Add(
                new UserNotificationPreference
                {
                    OrganizationId = _organizationAId,
                    UserId = _userId,
                    EmailEnabled = false,
                    InAppEnabled = false
                });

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
        Assert.All(escalations,
            e => Assert.Null(e.NotificationQueuedAt));

        Assert.False(await verifyDb.NotificationOutboxMessages
            .AnyAsync(n =>
                n.ComplaintId == _complaintAId &&
                (n.EventType == "SlaResponseOverdue" ||
                 n.EventType == "SlaResolutionOverdue")));

        Assert.False(await verifyDb.InAppNotifications
            .AnyAsync(n =>
                n.ComplaintId == _complaintAId &&
                (n.EventType == "SlaResponseOverdue" ||
                 n.EventType == "SlaResolutionOverdue")));
    }

    [Fact]
    public async Task BE11_Channels_Respect_All_Preference_Combinations()
    {
        using var scope = Factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var preference = new UserNotificationPreference
        {
            OrganizationId = _organizationAId,
            UserId = _userId,
            EmailEnabled = true,
            InAppEnabled = true
        };

        db.UserNotificationPreferences.Add(preference);
        await db.SaveChangesAsync();

        var combinations = new[]
        {
            (Email: true, InApp: true),
            (Email: true, InApp: false),
            (Email: false, InApp: true),
            (Email: false, InApp: false)
        };

        foreach (var combination in combinations)
        {
            preference.EmailEnabled = combination.Email;
            preference.InAppEnabled = combination.InApp;
            preference.UpdatedAt = DateTime.UtcNow;

            await db.SaveChangesAsync();

            var key = $"be11:channels:{Guid.NewGuid():N}";

            await ComplaintManagement.Application.Services.Notifications
                .NotificationChannelRouter.QueueAsync(
                    db,
                    _organizationAId,
                    _complaintAId,
                    _userId,
                    "ComplaintStatusChanged",
                    key,
                    CancellationToken.None);

            await db.SaveChangesAsync();

            var emailCount = await db.NotificationOutboxMessages
                .CountAsync(n => n.DeduplicationKey == key);

            var inAppCount = await db.InAppNotifications
                .CountAsync(n => n.DeduplicationKey == key);

            Assert.Equal(
                combination.Email ? 1 : 0,
                emailCount);

            Assert.Equal(
                combination.InApp ? 1 : 0,
                inAppCount);
        }
    }

    [Fact]
    public async Task BE11_Channels_Disabled_Email_Is_Suppressed_At_Delivery()
    {
        string key = $"be11:delivery:{Guid.NewGuid():N}";

        using (var setupScope = Factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            await ComplaintManagement.Application.Services.Notifications
                .NotificationChannelRouter.QueueAsync(
                    db,
                    _organizationAId,
                    _complaintAId,
                    _userId,
                    "ComplaintStatusChanged",
                    key,
                    CancellationToken.None);

            await db.SaveChangesAsync();

            Assert.True(await db.NotificationOutboxMessages
                .AnyAsync(n => n.DeduplicationKey == key));

            Assert.True(await db.InAppNotifications
                .AnyAsync(n => n.DeduplicationKey == key));

            // Change the preference after notification creation
            // but before the delivery worker processes the email.
            db.UserNotificationPreferences.Add(
                new UserNotificationPreference
                {
                    OrganizationId = _organizationAId,
                    UserId = _userId,
                    EmailEnabled = false,
                    InAppEnabled = true
                });

            await db.SaveChangesAsync();
        }

        var worker = Microsoft.Extensions.DependencyInjection
            .ActivatorUtilities.CreateInstance<
                ComplaintManagement.Api.HostedServices
                    .NotificationDeliveryWorker>(
                        Factory.Services);

        await worker.ProcessPendingOnceAsync();

        using var verifyScope = Factory.Services.CreateScope();

        var verifyDb = verifyScope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var email = await verifyDb.NotificationOutboxMessages
            .AsNoTracking()
            .SingleAsync(n => n.DeduplicationKey == key);

        Assert.Null(email.SentAt);
        Assert.NotNull(email.FailedAt);
        Assert.Equal(
            "EmailPreferenceDisabled",
            email.LastErrorCode);

        var inApp = await verifyDb.InAppNotifications
            .AsNoTracking()
            .SingleAsync(n => n.DeduplicationKey == key);

        Assert.Null(inApp.ReadAt);
        Assert.Equal(0, _emailService.SuccessfulSendCount);

        // Suppressed emails must not be retried.
        await worker.ProcessPendingOnceAsync();

        Assert.Equal(0, _emailService.SuccessfulSendCount);
    }

    [Fact]
    public async Task BE11_Preferences_Defaults_Update_And_Persist()
    {
        var endpoint =
            $"/api/organizations/{_organizationAId}/notifications/preferences/";

        using (var request = AuthorizedRequest(
            HttpMethod.Get, endpoint))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.True(json.RootElement
                .GetProperty("emailEnabled").GetBoolean());

            Assert.True(json.RootElement
                .GetProperty("inAppEnabled").GetBoolean());

            Assert.Equal(JsonValueKind.Null,
                json.RootElement.GetProperty("updatedAt").ValueKind);
        }

        using (var request = AuthorizedRequest(
            HttpMethod.Put, endpoint))
        {
            request.Content = JsonContent.Create(new
            {
                emailEnabled = false,
                inAppEnabled = true
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var request = AuthorizedRequest(
            HttpMethod.Put, endpoint))
        {
            request.Content = JsonContent.Create(new
            {
                emailEnabled = true,
                inAppEnabled = false
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var request = AuthorizedRequest(
            HttpMethod.Get, endpoint))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.True(json.RootElement
                .GetProperty("emailEnabled").GetBoolean());

            Assert.False(json.RootElement
                .GetProperty("inAppEnabled").GetBoolean());

            Assert.NotEqual(JsonValueKind.Null,
                json.RootElement.GetProperty("updatedAt").ValueKind);
        }

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var preference = await db.UserNotificationPreferences
            .AsNoTracking()
            .SingleAsync(p =>
                p.OrganizationId == _organizationAId &&
                p.UserId == _userId);

        Assert.True(preference.EmailEnabled);
        Assert.False(preference.InAppEnabled);

        Assert.Equal(1, await db.UserNotificationPreferences
            .CountAsync(p =>
                p.OrganizationId == _organizationAId &&
                p.UserId == _userId));
    }

    [Fact]
    public async Task BE11_Preferences_Enforce_User_And_Tenant_Isolation()
    {
        var endpoint =
            $"/api/organizations/{_organizationAId}/notifications/preferences/";

        var handler = await CreateMemberAsync(
            "ComplaintHandler", _organizationAId);

        // Any active member may configure their own preferences.
        using (var request = AuthorizedRequestAs(
            handler.UserId, HttpMethod.Put, endpoint))
        {
            request.Content = JsonContent.Create(new
            {
                emailEnabled = false,
                inAppEnabled = false
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        // The Owner must still see the default preferences.
        using (var request = AuthorizedRequest(
            HttpMethod.Get, endpoint))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync());

            Assert.True(json.RootElement
                .GetProperty("emailEnabled").GetBoolean());

            Assert.True(json.RootElement
                .GetProperty("inAppEnabled").GetBoolean());
        }

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var preferences = await db.UserNotificationPreferences
                .AsNoTracking()
                .Where(p => p.OrganizationId == _organizationAId)
                .ToListAsync();

            var onlyPreference = Assert.Single(preferences);

            Assert.Equal(handler.UserId, onlyPreference.UserId);
            Assert.False(onlyPreference.EmailEnabled);
            Assert.False(onlyPreference.InAppEnabled);
        }

        // A member of organization A cannot access organization B.
        using (var request = AuthorizedRequestAs(
            handler.UserId,
            HttpMethod.Get,
            $"/api/organizations/{_organizationBId}/notifications/preferences/"))
        using (var response = await Client.SendAsync(request))
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        // Anonymous users cannot access preferences.
        using var anonymousResponse = await Client.GetAsync(endpoint);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            anonymousResponse.StatusCode);
    }

    [Fact]
    public async Task BE11_Submission_Queues_Only_Eligible_Tenant_Administrators()
    {
        var administrator = await CreateMemberAsync(
            "OrganizationAdministrator", _organizationAId);

        var otherTenantAdministrator = await CreateMemberAsync(
            "OrganizationAdministrator", _organizationBId);

        using var request = AuthorizedRequest(
            HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/complaints");

        request.Content = JsonContent.Create(new
        {
            subject = "BE-11 notification submission",
            description = "Testing transactional notification creation."
        });

        using var response = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var json = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync());

        var complaintId = json.RootElement.GetProperty("id").GetInt32();

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

        var notifications = await db.NotificationOutboxMessages
            .AsNoTracking()
            .Where(n => n.ComplaintId == complaintId)
            .ToListAsync();

        var notification = Assert.Single(notifications);

        Assert.Equal(_organizationAId, notification.OrganizationId);
        Assert.Equal(administrator.UserId, notification.RecipientUserId);
        Assert.Equal("ComplaintSubmitted", notification.EventType);

        Assert.NotEqual(_userId, notification.RecipientUserId);
        Assert.NotEqual(
            otherTenantAdministrator.UserId,
            notification.RecipientUserId);

        Assert.Equal(0, notification.AttemptCount);
        Assert.Null(notification.SentAt);
        Assert.Null(notification.FailedAt);
        Assert.Null(notification.LeaseToken);

        Assert.Equal(
            $"complaint:{complaintId}:submitted:user:{administrator.UserId}",
            notification.DeduplicationKey);

        // Default preferences must create a matching in-app entry.
        var inApp = Assert.Single(
            await db.InAppNotifications.AsNoTracking()
                .Where(n => n.ComplaintId == complaintId)
                .ToListAsync());

        Assert.Equal(_organizationAId, inApp.OrganizationId);
        Assert.Equal(administrator.UserId, inApp.RecipientUserId);
        Assert.Equal("ComplaintSubmitted", inApp.EventType);
        Assert.Equal(notification.DeduplicationKey, inApp.DeduplicationKey);
        Assert.Null(inApp.ReadAt);

        // No inbox entry for the submitter or a different tenant.
        Assert.NotEqual(_userId, inApp.RecipientUserId);
        Assert.NotEqual(otherTenantAdministrator.UserId, inApp.RecipientUserId);
    }

    [Fact]
    public async Task BE11_Assignment_Queues_One_Notification_For_Handler()
    {
        var handler = await CreateMemberAsync(
            "ComplaintHandler", _organizationAId);

        var endpoint =
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/assignment";

        using (var request = AuthorizedRequest(HttpMethod.Patch, endpoint))
        {
            request.Content = JsonContent.Create(new
            {
                assignedToUserId = handler.UserId,
                reason = "BE-11 assignment notification test"
            });

            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var repeat = AuthorizedRequest(HttpMethod.Patch, endpoint))
        {
            repeat.Content = JsonContent.Create(new
            {
                assignedToUserId = handler.UserId,
                reason = "Repeated assignment"
            });

            using var response = await Client.SendAsync(repeat);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        }

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ComplaintDbContext>();

        var notification = Assert.Single(
            await db.NotificationOutboxMessages.AsNoTracking()
                .Where(n =>
                    n.OrganizationId == _organizationAId &&
                    n.ComplaintId == _complaintAId)
                .ToListAsync());

        Assert.Equal(handler.UserId, notification.RecipientUserId);
        Assert.Equal("ComplaintAssigned", notification.EventType);
        Assert.Equal(0, notification.AttemptCount);
        Assert.Null(notification.SentAt);

        var history = await db.ComplaintAssignmentHistory
            .AsNoTracking()
            .SingleAsync(h =>
                h.OrganizationId == _organizationAId &&
                h.ComplaintId == _complaintAId);

        Assert.Equal(
            $"assignment:{history.Id}:user:{handler.UserId}",
            notification.DeduplicationKey);

        // Repeated assignment attempts must not duplicate either channel.
        var inApp = Assert.Single(
            await db.InAppNotifications.AsNoTracking()
                .Where(n =>
                    n.OrganizationId == _organizationAId &&
                    n.ComplaintId == _complaintAId)
                .ToListAsync());

        Assert.Equal(handler.UserId, inApp.RecipientUserId);
        Assert.Equal("ComplaintAssigned", inApp.EventType);
        Assert.Equal(notification.DeduplicationKey, inApp.DeduplicationKey);
        Assert.Null(inApp.ReadAt);
    }
}

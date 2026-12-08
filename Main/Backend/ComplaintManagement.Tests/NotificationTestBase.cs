using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ComplaintManagement.Api.HostedServices;
using ComplaintManagement.Domain.Entities;
using ComplaintManagement.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ComplaintManagement.Tests;

/// <summary>Shared setup for the notification and live-update tests.</summary>
public abstract class NotificationTestBase(SqlServerFixture sqlServer) : IntegrationTestBase(sqlServer)
{
    protected const string Description = "Belongs to tenant A";
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected async Task<T> Db<T>(Func<ComplaintDbContext, Task<T>> action)
    {
        using var scope = Factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ComplaintDbContext>());
    }

    protected Task<int> CreateOutsiderAsync() => CreateConfirmedUserAsync($"person-{Guid.NewGuid():N}@example.invalid");

    protected Task<string> EmailOf(int userId) =>
        Db(db => db.Users.Where(u => u.Id == userId).Select(u => u.Email!).SingleAsync(Ct));

    /// <summary>Gives complaint A a reference, a registered submitter and perhaps an assignee.</summary>
    protected Task<string> ArrangeComplaintAsync(int? submitterId, int? assigneeId = null) =>
        Db(async db =>
        {
            var complaint = await db.Complaints.SingleAsync(c => c.Id == _complaintAId, Ct);
            complaint.PublicReference ??= "CMP-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
            complaint.SubmittedByUserId = submitterId;
            complaint.AssignedToUserId = assigneeId;
            await db.SaveChangesAsync(Ct);
            return complaint.PublicReference;
        });

    protected async Task SendAsync(HttpRequestMessage request, object? body = null, HttpStatusCode expected = HttpStatusCode.Created)
    {
        using (request)
        {
            if (body is not null) request.Content = JsonContent.Create(body);
            using var response = await Client.SendAsync(request, Ct);
            Assert.True(response.StatusCode == expected,
                $"{request.Method} {request.RequestUri}: expected {expected}, received {response.StatusCode}");
        }
    }

    protected async Task<JsonElement> ReadAsync(
        int userId, HttpMethod method, string path, object? body = null, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var request = AuthorizedRequestAs(userId, method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        using var response = await Client.SendAsync(request, Ct);
        Assert.True(response.StatusCode == expected, $"{method} {path}: expected {expected}, received {response.StatusCode}");
        var text = await response.Content.ReadAsStringAsync(Ct);
        using var json = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
        return json.RootElement.Clone();
    }

    protected Task StaffMessageAsync(int userId, string type, string text) =>
        SendAsync(AuthorizedRequestAs(userId, HttpMethod.Post,
            $"/api/organizations/{_organizationAId}/complaints/{_complaintAId}/messages"),
            new { messageType = type, body = text });

    protected Task ComplainantReplyAsync(int userId, string reference, string text = "More information") =>
        SendAsync(AuthorizedRequestAs(userId, HttpMethod.Post, $"/api/public/complaints/{reference}/messages"),
            new { body = text });

    /// <summary>Who was told about an event, per channel.</summary>
    protected Task<(int[] Email, int[] InApp)> RecipientsAsync(string eventType, int? complaintId = null)
    {
        var id = complaintId ?? _complaintAId;
        return Db(async db => (
            await db.NotificationOutboxMessages.Where(n => n.ComplaintId == id && n.EventType == eventType)
                .Select(n => n.RecipientUserId).OrderBy(r => r).ToArrayAsync(Ct),
            await db.InAppNotifications.Where(n => n.ComplaintId == id && n.EventType == eventType)
                .Select(n => n.RecipientUserId).OrderBy(r => r).ToArrayAsync(Ct)));
    }

    protected async Task AssertToldOnly(string eventType, params int[] expected)
    {
        var (email, inApp) = await RecipientsAsync(eventType);
        Assert.Equal(expected.Order(), email);
        Assert.Equal(expected.Order(), inApp);
    }

    protected Task<int> NotificationCountAsync() => Db(async db =>
        await db.NotificationOutboxMessages.CountAsync(Ct) + await db.InAppNotifications.CountAsync(Ct));

    protected Task DeliverAsync() =>
        ActivatorUtilities.CreateInstance<NotificationDeliveryWorker>(Factory.Services).ProcessPendingOnceAsync(Ct);

    protected Task<long> AddInboxItemAsync(int recipientId, string eventType = "ComplaintAssigned") => Db(async db =>
    {
        var item = new InAppNotification
        {
            OrganizationId = _organizationAId, ComplaintId = _complaintAId, RecipientUserId = recipientId,
            EventType = eventType, DeduplicationKey = Guid.NewGuid().ToString("N"), CreatedAt = DateTime.UtcNow
        };
        db.InAppNotifications.Add(item);
        await db.SaveChangesAsync(Ct);
        return item.Id;
    });

    protected Task DeactivateMembershipAsync(int membershipId) => Db(db => db.OrganizationMemberships
        .Where(m => m.Id == membershipId)
        .ExecuteUpdateAsync(set => set.SetProperty(m => m.IsActive, false), Ct));
}

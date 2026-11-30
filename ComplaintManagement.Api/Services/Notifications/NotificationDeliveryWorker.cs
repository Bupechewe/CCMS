using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Models;
using ComplaintManagement.Api.Services.Email;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Services.Notifications;

public sealed class NotificationDeliveryWorker : BackgroundService
{
    private const int MaxAttempts = 5;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<NotificationDeliveryWorker> _logger;

    public NotificationDeliveryWorker(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<NotificationDeliveryWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_configuration.GetValue<bool>("NotificationDelivery:Enabled"))
        {
            _logger.LogInformation(
                "Notification delivery worker is disabled.");
            return;
        }

        _logger.LogInformation("Notification delivery worker started.");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception)
            {
                // Never log SMTP credentials, message bodies or exception text.
                _logger.LogError(
                    "Notification batch processing failed. Will retry.");
            }

            try
            {
                await Task.Delay(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    // Process one batch explicitly, including from integration tests.
    // Uses the same delivery logic as the scheduled background worker.
    public Task ProcessPendingOnceAsync(
        CancellationToken cancellationToken = default)
        => ProcessBatchAsync(cancellationToken);

    private async Task ProcessBatchAsync(CancellationToken ct)
    {
        List<long> ids;

        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<ComplaintDbContext>();

            var now = DateTime.UtcNow;

            ids = await db.NotificationOutboxMessages
                .AsNoTracking()
                .Where(n =>
                    n.SentAt == null &&
                    n.FailedAt == null &&
                    n.AttemptCount < MaxAttempts &&
                    n.NextAttemptAt <= now &&
                    (n.LeaseExpiresAt == null ||
                     n.LeaseExpiresAt <= now))
                .OrderBy(n => n.NextAttemptAt)
                .ThenBy(n => n.Id)
                .Select(n => n.Id)
                .Take(20)
                .ToListAsync(ct);
        }

        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                await ProcessOneAsync(id, ct);
            }
            catch (OperationCanceledException)
                when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                _logger.LogError(
                    "Notification processing failed for outbox ID {OutboxId}.",
                    id);
            }
        }
    }

    private async Task ProcessOneAsync(long id, CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();

        var db = scope.ServiceProvider
            .GetRequiredService<ComplaintDbContext>();

        var email = scope.ServiceProvider
            .GetRequiredService<IEmailService>();

        var now = DateTime.UtcNow;
        var token = Guid.NewGuid();

        // Atomic claim: competing workers cannot claim the same pending row.
        var claimed = await db.NotificationOutboxMessages
            .Where(n =>
                n.Id == id &&
                n.SentAt == null &&
                n.FailedAt == null &&
                n.AttemptCount < MaxAttempts &&
                n.NextAttemptAt <= now &&
                (n.LeaseExpiresAt == null ||
                 n.LeaseExpiresAt <= now))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(n => n.LeaseToken, (Guid?)token)
                .SetProperty(
                    n => n.LeaseExpiresAt,
                    (DateTime?)now.Add(LeaseDuration))
                .SetProperty(
                    n => n.AttemptCount,
                    n => n.AttemptCount + 1), ct);

        if (claimed != 1)
            return;

        var message = await db.NotificationOutboxMessages
            .AsNoTracking()
            .SingleAsync(n => n.Id == id && n.LeaseToken == token, ct);

        if (!IsSupportedEvent(message.EventType))
        {
            await MarkTerminalAsync(
                db, id, token, "UnsupportedEvent", ct);
            return;
        }

        // Resolve current recipient eligibility at delivery time.
        // Do not rely on eligibility when the message was originally queued.
        var recipient = await db.Users
            .AsNoTracking()
            .Where(u =>
                u.Id == message.RecipientUserId &&
                u.IsActive &&
                u.EmailConfirmed &&
                u.Email != null &&
                db.OrganizationMemberships.Any(m =>
                    m.UserId == u.Id &&
                    m.OrganizationId == message.OrganizationId &&
                    m.IsActive &&
                    m.Organization.IsActive))
            .Select(u => u.Email)
            .SingleOrDefaultAsync(ct);

        if (string.IsNullOrWhiteSpace(recipient))
        {
            await MarkTerminalAsync(
                db, id, token, "RecipientIneligible", ct);
            return;
        }

        // A user may disable email after the event was queued.
        // Recheck preferences immediately before delivery.
        var emailPreference = await db.UserNotificationPreferences
            .AsNoTracking()
            .Where(p =>
                p.OrganizationId == message.OrganizationId &&
                p.UserId == message.RecipientUserId)
            .Select(p => (bool?)p.EmailEnabled)
            .SingleOrDefaultAsync(ct);

        if (emailPreference == false)
        {
            await MarkTerminalAsync(
                db, id, token, "EmailPreferenceDisabled", ct);
            return;
        }

        // No complaint description, internal notes, access token,
        // guest credentials or personal information in the email.
        var subject = message.EventType switch
        {
            "ComplaintSubmitted" => "New complaint submitted",
            "ComplaintAssigned" => "Complaint assignment updated",
            "ComplaintStatusChanged" => "Complaint status updated",
            "SlaResponseOverdue" => "Complaint response SLA overdue",
            "SlaResolutionOverdue" => "Complaint resolution SLA overdue",
            _ => "Complaint notification"
        };

        const string body =
            "<p>A complaint event requires your attention.</p>" +
            "<p>Sign in to your organization's complaint management " +
            "system to view the details.</p>";

        try
        {
            using var timeout =
                CancellationTokenSource.CreateLinkedTokenSource(ct);

            // Keep delivery time shorter than the processing lease.
            timeout.CancelAfter(TimeSpan.FromSeconds(45));

            await email.SendEmailAsync(
                recipient, subject, body, timeout.Token);
        }
        catch (OperationCanceledException)
            when (ct.IsCancellationRequested)
        {
            // Lease expiry will allow recovery after shutdown.
            throw;
        }
        catch (Exception)
        {
            // Store a fixed error code, never raw SMTP exception messages.
            await MarkDeliveryFailureAsync(
                db, message, token, ct);
            return;
        }

        var sentAt = DateTime.UtcNow;

        await db.NotificationOutboxMessages
            .Where(n => n.Id == id && n.LeaseToken == token)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(n => n.SentAt, (DateTime?)sentAt)
                .SetProperty(n => n.LeaseToken, (Guid?)null)
                .SetProperty(n => n.LeaseExpiresAt, (DateTime?)null)
                .SetProperty(n => n.LastErrorCode, (string?)null), ct);
    }

    private static bool IsSupportedEvent(string eventType) =>
        eventType is
            "ComplaintSubmitted" or
            "ComplaintAssigned" or
            "ComplaintStatusChanged" or
            "SlaResponseOverdue" or
            "SlaResolutionOverdue";

    private static Task<int> MarkTerminalAsync(
        ComplaintDbContext db,
        long id,
        Guid token,
        string errorCode,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        return db.NotificationOutboxMessages
            .Where(n => n.Id == id && n.LeaseToken == token)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(n => n.FailedAt, (DateTime?)now)
                .SetProperty(n => n.LastErrorCode, errorCode)
                .SetProperty(n => n.LeaseToken, (Guid?)null)
                .SetProperty(n => n.LeaseExpiresAt, (DateTime?)null), ct);
    }

    private static Task<int> MarkDeliveryFailureAsync(
        ComplaintDbContext db,
        NotificationOutboxMessage message,
        Guid token,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        if (message.AttemptCount >= MaxAttempts)
        {
            return MarkTerminalAsync(
                db, message.Id, token, "DeliveryAttemptsExhausted", ct);
        }

        var retryDelay = TimeSpan.FromMinutes(
            Math.Pow(2, message.AttemptCount - 1));

        return db.NotificationOutboxMessages
            .Where(n => n.Id == message.Id && n.LeaseToken == token)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(n => n.NextAttemptAt, now.Add(retryDelay))
                .SetProperty(n => n.LastErrorCode, "DeliveryFailed")
                .SetProperty(n => n.LeaseToken, (Guid?)null)
                .SetProperty(n => n.LeaseExpiresAt, (DateTime?)null), ct);
    }
}

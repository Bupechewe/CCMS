using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Common;
using System.Text.Encodings.Web;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Services.Notifications;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Api.HostedServices;

public sealed class NotificationDeliveryWorker : BackgroundService
{
    private const int DefaultMaxAttempts = 5;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<NotificationDeliveryWorker> _logger;
    private readonly JobMonitor _jobs;

    // "NotificationDelivery:MaxAttempts", kept between 1 and 10 so a bad setting cannot retry for ever.
    private int MaxAttempts => Math.Clamp(
        _configuration.GetValue("NotificationDelivery:MaxAttempts", DefaultMaxAttempts), 1, 10);

    public NotificationDeliveryWorker(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<NotificationDeliveryWorker> logger,
        JobMonitor jobs)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _logger = logger;
        _jobs = jobs;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _jobs.Configured(JobMonitor.NotificationDelivery, _configuration.GetValue<bool>("NotificationDelivery:Enabled"));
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
                _jobs.Ran(JobMonitor.NotificationDelivery, true);
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception)
            {
                _jobs.Ran(JobMonitor.NotificationDelivery, false);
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
        var maxAttempts = MaxAttempts;

        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<IApplicationDbContext>();

            var now = DateTime.UtcNow;

            ids = await db.NotificationOutboxMessages
                .AsNoTracking()
                .Where(n =>
                    n.SentAt == null &&
                    n.FailedAt == null &&
                    n.AttemptCount < maxAttempts &&
                    n.NextAttemptAt <= now &&
                    (n.LeaseExpiresAt == null ||
                     n.LeaseExpiresAt <= now))
                // Staff emails of a suspended organization wait; a complainant's own emails still go.
                .Where(n =>
                    !db.Organizations.Any(o => o.Id == n.OrganizationId && o.SuspendedAt != null) ||
                    db.Complaints.Any(c => c.Id == n.ComplaintId && c.OrganizationId == n.OrganizationId &&
                        c.SubmittedByUserId == n.RecipientUserId))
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
            .GetRequiredService<IApplicationDbContext>();

        var email = scope.ServiceProvider
            .GetRequiredService<IEmailService>();

        var now = DateTime.UtcNow;
        var token = Guid.NewGuid();

        // Atomic claim: competing workers cannot claim the same pending row.
        var maxAttempts = MaxAttempts;
        var claimed = await db.NotificationOutboxMessages
            .Where(n =>
                n.Id == id &&
                n.SentAt == null &&
                n.FailedAt == null &&
                n.AttemptCount < maxAttempts &&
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

        if (!NotificationEvents.IsSupported(message.EventType))
        {
            await MarkTerminalAsync(
                db, id, token, "UnsupportedEvent", ct);
            return;
        }

        // Suspended since it was selected: put it back untouched, to be sent after the organization is restored.
        if (await OrganizationSuspension.IsSuspendedAsync(db, message.OrganizationId, ct) &&
            !await db.Complaints.AnyAsync(c => c.Id == message.ComplaintId && c.OrganizationId == message.OrganizationId &&
                c.SubmittedByUserId == message.RecipientUserId, ct))
        {
            await db.NotificationOutboxMessages
                .Where(n => n.Id == id && n.LeaseToken == token)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(n => n.AttemptCount, n => n.AttemptCount - 1)
                    .SetProperty(n => n.LeaseToken, (Guid?)null)
                    .SetProperty(n => n.LeaseExpiresAt, (DateTime?)null), ct);
            return;
        }

        // Resolve current recipient eligibility at delivery time.
        // Do not rely on eligibility when the message was originally queued.
        var audience = await ComplaintVisibility.AudienceAsync(
            db, message.OrganizationId, message.ComplaintId, message.RecipientUserId, ct);

        var recipient = audience == ComplaintAudience.None ||
            (audience == ComplaintAudience.Complainant && !NotificationEvents.MayReachComplainant(message.EventType))
            ? null
            : await db.Users.AsNoTracking()
                .Where(u => u.Id == message.RecipientUserId)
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
        var preference = await NotificationPreferences.ReadAsync(
            db, message.OrganizationId, message.RecipientUserId, ct);

        if (!preference.Email)
        {
            await MarkTerminalAsync(
                db, id, token, "EmailPreferenceDisabled", ct);
            return;
        }

        var complaint = await db.Complaints.AsNoTracking()
            .Where(c => c.Id == message.ComplaintId && c.OrganizationId == message.OrganizationId)
            .Select(c => new { c.Subject, c.PublicReference })
            .SingleAsync(ct);

        var emailOptions = scope.ServiceProvider.GetRequiredService<IOptions<EmailOptions>>().Value;
        var (subject, body) = Compose(
            emailOptions.VerificationBaseUrl, message, audience, complaint.Subject, complaint.PublicReference);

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
            // Neither the message nor the SMTP exception text is logged: both can hold personal data.
            _logger.LogWarning(
                "Notification e-mail {OutboxId} failed on attempt {Attempt} of {MaxAttempts}.",
                id, message.AttemptCount, maxAttempts);

            // Store a fixed error code, never raw SMTP exception messages.
            await MarkDeliveryFailureAsync(
                db, message, token, maxAttempts, ct);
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

    // Only the event, the complaint title, the shortened reference and a link. Never the description,
    // message text, attachments or any tracking credential. Following the link still requires sign-in.
    private static (string Subject, string Body) Compose(
        string baseUrl, NotificationOutboxMessage message, ComplaintAudience audience,
        string title, string? reference)
    {
        var eventName = NotificationEvents.Name(message.EventType, audience);
        var shortReference = reference is null ? null : NotificationEvents.ShortReference(reference);
        var root = baseUrl.TrimEnd('/');
        var link = audience == ComplaintAudience.Staff
            ? $"{root}/complaints/{message.ComplaintId}?organization={message.OrganizationId}"
            : reference is null
                ? $"{root}/my-complaints"
                : $"{root}/public/complaints/{Uri.EscapeDataString(reference)}/track?mode=registered";

        var encoder = HtmlEncoder.Default;
        var body =
            $"<p>{encoder.Encode(eventName)}</p>" +
            $"<p>Complaint: {encoder.Encode(title)}</p>" +
            (shortReference is null ? "" : $"<p>Reference: {encoder.Encode(shortReference)}</p>") +
            $"<p><a href=\"{encoder.Encode(link)}\">Open in the complaint management system</a></p>" +
            "<p>You can change email notifications on the Notifications page.</p>";

        return (shortReference is null ? eventName : $"{eventName} ({shortReference})", body);
    }

    private static Task<int> MarkTerminalAsync(
        IApplicationDbContext db,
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
        IApplicationDbContext db,
        NotificationOutboxMessage message,
        Guid token,
        int maxAttempts,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        if (message.AttemptCount >= maxAttempts)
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

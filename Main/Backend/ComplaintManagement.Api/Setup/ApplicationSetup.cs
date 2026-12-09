using System.Net.Mail;
using ComplaintManagement.Api.HostedServices;
using ComplaintManagement.Api.Security;
using ComplaintManagement.Application;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Infrastructure;
using ComplaintManagement.Infrastructure.Attachments;

namespace ComplaintManagement.Api.Setup;

/// <summary>Database, application services, options and background jobs.</summary>
internal static class ApplicationSetup
{
    internal static void AddCcmsApplication(this WebApplicationBuilder builder)
    {
        var connectionString = builder.Configuration.GetConnectionString("ComplaintDatabase")
            ?? throw new InvalidOperationException("Database connection string is missing.");
        builder.Services.AddInfrastructure(connectionString);
        builder.Services.AddApplication();
        builder.Services.AddScoped<ICursorProtector, DataProtectionCursorProtector>();
        builder.Services.AddSingleton<IPayloadProtector, DataProtectionPayloadProtector>();
        // Bound from DI so that test hosts can override the values.
        builder.Services.AddOptions<IdempotencyOptions>().BindConfiguration("Idempotency");

        builder.Services.AddOptions<EmailOptions>()
            .Bind(builder.Configuration.GetSection("Email"))
            .Validate(o => !string.IsNullOrWhiteSpace(o.SmtpHost), "Email SMTP host is required.")
            .Validate(o => o.SmtpPort is > 0 and <= 65535, "Email SMTP port is invalid.")
            .Validate(o => o.HasValidSecurityMode, "Email SecurityMode must be StartTls, SslOnConnect or None.")
            .Validate(o => !builder.Environment.IsProduction() || !o.IsUnencrypted,
                "Production email must be encrypted.")
            .Validate(o => !o.Authenticates || !string.IsNullOrWhiteSpace(o.SmtpUsername), "Email SMTP username is required.")
            .Validate(o => !o.Authenticates || !string.IsNullOrWhiteSpace(o.SmtpPassword), "Email SMTP password is required.")
            .Validate(o => MailAddress.TryCreate(o.SenderEmail, out var sender) && sender.Address == o.SenderEmail,
                "Email sender must be a valid email address.")
            .Validate(o => !builder.Environment.IsProduction() || !o.UsesSandboxSmtp,
                "Production email requires an SMTP relay that delivers to real inboxes.")
            .Validate(o => o.HasValidLinkBase(builder.Environment.IsProduction()),
                "Email:VerificationBaseUrl must be the frontend HTTP(S) base URL without a query or fragment. Production requires a public HTTPS URL.")
            .ValidateOnStart();
        builder.Services.Configure<AttachmentStorageOptions>(builder.Configuration.GetSection("AttachmentStorage"));
        builder.Services.Configure<AnonymousRetentionOptions>(builder.Configuration.GetSection("AnonymousRetention"));
        builder.Services.Configure<ReportingOptions>(builder.Configuration.GetSection("Reporting"));
        // One instance, both to accept work and to run it.
        builder.Services.AddSingleton<AccountEmailQueue>();
        builder.Services.AddSingleton<IAccountEmailQueue>(services => services.GetRequiredService<AccountEmailQueue>());
        builder.Services.AddHostedService(services => services.GetRequiredService<AccountEmailQueue>());
        builder.Services.AddHostedService<AttachmentRetentionWorker>();
        builder.Services.AddHostedService<AnonymousComplaintRetentionWorker>();
        builder.Services.AddHostedService<NotificationDeliveryWorker>();
        builder.Services.AddHostedService<SlaEscalationWorker>();
        builder.Services.AddHostedService<IdempotencyCleanupWorker>();
        builder.Services.AddOptions<SignInSessionOptions>().BindConfiguration("Sessions")
            .Validate(o => o.RefreshTokenDays is >= 1 and <= 90, "Sessions:RefreshTokenDays must be from 1 to 90.")
            .Validate(o => o.AbsoluteDays >= o.RefreshTokenDays && o.AbsoluteDays <= 365,
                "Sessions:AbsoluteDays must be at least Sessions:RefreshTokenDays and at most 365.")
            .ValidateOnStart();
        builder.Services.AddHostedService<AccountCleanupWorker>();
        builder.Services.AddOptions<AccountDeletionOptions>().BindConfiguration("AccountDeletion")
            .Validate(o => o.GraceDays >= 0 && o.IntervalHours is >= 0 and <= 168,
                "AccountDeletion needs GraceDays of 0 or more and IntervalHours between 0 and 168.")
            .ValidateOnStart();
        builder.Services.AddHostedService<AccountDeletionWorker>();
        builder.Services.AddOptions<AccountAuditOptions>().BindConfiguration("AccountAudit")
            .Validate(o => o.RetentionDays >= 0 && o.CleanupIntervalHours is >= 0 and <= 168,
                "AccountAudit needs RetentionDays of 0 or more and CleanupIntervalHours between 0 and 168.")
            .ValidateOnStart();
        builder.Services.AddHostedService<AccountAuditRetentionWorker>();
        builder.Services.AddOptions<PlatformAdminOptions>().BindConfiguration("PlatformAdmin");
        builder.Services.AddHostedService<PlatformAdminStartup>();
    }
}

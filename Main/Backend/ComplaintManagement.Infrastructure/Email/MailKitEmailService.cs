using ComplaintManagement.Application.Configuration;
using Microsoft.Extensions.Logging;
using ComplaintManagement.Application.Interfaces;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace ComplaintManagement.Infrastructure.Email;

public class MailKitEmailService(
    IOptions<EmailOptions> options, ILogger<MailKitEmailService> logger) : IEmailService
{
    public async Task SendEmailAsync(
        string recipient,
        string subject,
        string htmlBody,
        CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        var message = new MimeMessage
        {
            Subject = subject,
            Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody()
        };
        message.From.Add(new MailboxAddress(settings.SenderName, settings.SenderEmail));
        message.To.Add(MailboxAddress.Parse(recipient));

        using var client = new SmtpClient { Timeout = 30_000 };
        var stage = "connect";
        try
        {
            await client.ConnectAsync(settings.SmtpHost.Trim(), settings.SmtpPort, Security(settings), cancellationToken);
            stage = "authenticate";
            if (settings.Authenticates)
                await client.AuthenticateAsync(settings.SmtpUsername, settings.SmtpPassword, cancellationToken);
            stage = "send";
            await client.SendAsync(new SmtpSendRequest(message), cancellationToken);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested)
        {
            // SMTP reply text can contain addresses. Log the numeric status and error type only.
            var statusCode = error is SmtpCommandException rejected ? (int?)rejected.StatusCode : null;
            logger.LogWarning("SMTP failed during {Stage} ({ErrorType}, status {SmtpStatus}).",
                stage, error.GetType().Name, statusCode);
            throw;
        }

        // The relay has already accepted the message. A failed QUIT should not trigger another send.
        try
        {
            await client.DisconnectAsync(true, cancellationToken);
        }
        catch (Exception error) when (error is IOException or SmtpCommandException or OperationCanceledException)
        {
            logger.LogDebug("SMTP connection closed after the relay accepted the message.");
        }
    }

    private static SecureSocketOptions Security(EmailOptions settings) =>
        settings.SecurityMode?.Trim().ToUpperInvariant() switch
        {
            "NONE" => SecureSocketOptions.None,
            "STARTTLS" => SecureSocketOptions.StartTls,
            "SSLONCONNECT" => SecureSocketOptions.SslOnConnect,
            _ => settings.SmtpPort == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls
        };
}

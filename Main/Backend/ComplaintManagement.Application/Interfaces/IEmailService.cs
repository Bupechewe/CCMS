
namespace ComplaintManagement.Application.Interfaces;

public interface IEmailService
{
    Task SendEmailAsync(
        string recipient,
        string subject,
        string htmlBody,
        CancellationToken cancellationToken = default
    );
}
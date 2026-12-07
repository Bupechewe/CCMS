namespace ComplaintManagement.Application.Configuration;

public class EmailOptions
{
    public string SmtpHost { get; set; } = string.Empty;
    public int SmtpPort { get; set; }
    public string SmtpUsername { get; set; } = string.Empty;
    public string SmtpPassword { get; set; } = string.Empty;
    public string SenderEmail { get; set; } = string.Empty;
    public string SenderName { get; set; } = string.Empty;
    public string VerificationBaseUrl { get; set; } = string.Empty;

    public bool UsesSandboxSmtp
    {
        get
        {
            var host = SmtpHost?.Trim().TrimEnd('.');
            return string.Equals(host, "sandbox.smtp.mailtrap.io", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(host, "smtp.mailtrap.io", StringComparison.OrdinalIgnoreCase);
        }
    }

    public bool HasValidLinkBase(bool production) =>
        Uri.TryCreate(VerificationBaseUrl, UriKind.Absolute, out var url) &&
        url.Scheme is "http" or "https" && url.Host.Length > 0 &&
        url.UserInfo.Length == 0 && url.Query.Length == 0 && url.Fragment.Length == 0 &&
        (!production || (url.Scheme == "https" && !url.IsLoopback &&
            url.HostNameType != UriHostNameType.Unknown &&
            !url.Host.TrimEnd('.').Equals("localhost", StringComparison.OrdinalIgnoreCase) &&
            !url.Host.TrimEnd('.').EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)));
}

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

    /// <summary>
    /// "StartTls", "SslOnConnect" or "None". Empty picks SslOnConnect on port 465 and StartTls elsewhere.
    /// "None" is for a local test inbox only: it needs no user name or password and is refused in production.
    /// </summary>
    public string SecurityMode { get; set; } = string.Empty;

    public bool IsUnencrypted => string.Equals(SecurityMode, "None", StringComparison.OrdinalIgnoreCase);

    public bool HasValidSecurityMode => string.IsNullOrWhiteSpace(SecurityMode) || IsUnencrypted ||
        string.Equals(SecurityMode, "StartTls", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(SecurityMode, "SslOnConnect", StringComparison.OrdinalIgnoreCase);

    /// <summary>A password is never sent to a server that was reached without encryption.</summary>
    public bool Authenticates => !IsUnencrypted;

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

namespace ComplaintManagement.Domain.Entities;

/// <summary>
/// Remembers a completed create request for a limited time, so a retry returns the first result.
/// The key is stored as a hash and the response encrypted, because it can hold a tracking credential.
/// </summary>
public sealed class IdempotencyRecord
{
    public long Id { get; set; }
    /// <summary>Who the key belongs to: an account, a tracking credential or an organization's public form.</summary>
    public string Scope { get; set; } = string.Empty;
    public string KeyHash { get; set; } = string.Empty;
    public string RequestHash { get; set; } = string.Empty;
    public int StatusCode { get; set; }
    public string? Location { get; set; }
    public string ProtectedResponse { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
}

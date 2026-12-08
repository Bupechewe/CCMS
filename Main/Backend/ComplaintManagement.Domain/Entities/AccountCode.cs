namespace ComplaintManagement.Domain.Entities;

/// <summary>A short emailed code. Only its keyed hash is kept; an account holds one per purpose.</summary>
public sealed class AccountCode
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public string Purpose { get; set; } = string.Empty;
    public string CodeHash { get; set; } = string.Empty;
    public DateTime SentAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public int FailedAttempts { get; set; }
}

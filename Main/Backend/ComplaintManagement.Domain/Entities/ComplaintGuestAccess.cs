namespace ComplaintManagement.Domain.Entities;

/// <summary>Hashed bearer credential for guest access to one complaint.</summary>
public sealed class ComplaintGuestAccess
{
    public long Id { get; set; }
    public int ComplaintId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public Complaint Complaint { get; set; } = null!;
}

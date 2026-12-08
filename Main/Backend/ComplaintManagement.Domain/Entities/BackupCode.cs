namespace ComplaintManagement.Domain.Entities;

/// <summary>A one-time recovery code, saved by its owner in advance. Only its keyed hash is kept.</summary>
public sealed class BackupCode
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public string CodeHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

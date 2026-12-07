namespace ComplaintManagement.Domain.Entities;

/// <summary>Private file metadata. Binary content is stored outside the web root.</summary>
public sealed class ComplaintAttachment
{
    public long Id { get; set; }
    public int OrganizationId { get; set; }
    public int ComplaintId { get; set; }
    public int? UploadedByUserId { get; set; }
    public int? DeletedByUserId { get; set; }
    public string? StorageKey { get; set; }
    public string OriginalFileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public string Sha256Hash { get; set; } = string.Empty;
    public string Visibility { get; set; } = "Public";
    public DateTime CreatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public string? DeletionReason { get; set; }
    public DateTime? PurgedAt { get; set; }
}

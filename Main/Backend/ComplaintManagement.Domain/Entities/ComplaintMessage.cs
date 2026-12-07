namespace ComplaintManagement.Domain.Entities;

/// <summary>Append-only communication entry. Internal notes are never returned to complainants.</summary>
public sealed class ComplaintMessage
{
    public long Id { get; set; }
    public int OrganizationId { get; set; }
    public int ComplaintId { get; set; }
    public int? AuthorUserId { get; set; }
    public string? GuestAuthorName { get; set; }
    public string MessageType { get; set; } = "PublicReply";
    public string Body { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

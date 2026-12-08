namespace ComplaintManagement.Domain.Entities;

/// <summary>Which version of which terms an account accepted, and when. Append-only.</summary>
public sealed class TermsAcceptance
{
    public long Id { get; set; }
    public int UserId { get; set; }
    /// <summary>Null for the platform terms.</summary>
    public int? OrganizationId { get; set; }
    public int Version { get; set; }
    public DateTime AcceptedAt { get; set; }
}

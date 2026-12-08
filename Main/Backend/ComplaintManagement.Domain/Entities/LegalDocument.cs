namespace ComplaintManagement.Domain.Entities;

/// <summary>
/// An organization's own privacy or terms wording. Each publication is a new version; earlier ones are kept.
/// Where an organization has published nothing, the platform draft text applies.
/// </summary>
public sealed class LegalDocument
{
    public int Id { get; set; }
    public int OrganizationId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public int Version { get; set; }
    public string Body { get; set; } = string.Empty;
    /// <summary>When an owner or administrator confirmed this as the organization's wording.</summary>
    public DateTime ConfirmedAt { get; set; }
    public int ConfirmedByUserId { get; set; }
}

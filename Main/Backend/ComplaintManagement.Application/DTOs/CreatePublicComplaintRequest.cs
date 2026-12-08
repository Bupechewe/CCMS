namespace ComplaintManagement.Application.DTOs;

public sealed class CreatePublicComplaintRequest
{
    public string? SubmissionMode { get; set; }

    public string Subject { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    public int? CategoryId { get; set; }
    public int? DepartmentId { get; set; }

    public string? GuestName { get; set; }
    public string? GuestEmail { get; set; }

    /// <summary>The version key of the terms the person accepted on the form.</summary>
    public string? AcceptedTerms { get; set; }
}

namespace ComplaintManagement.Application.DTOs;

public sealed class UpdateComplaintSubmissionSettingsRequest
{
    public bool? AllowRegisteredSubmissions { get; set; }
    public bool? AllowGuestSubmissions { get; set; }
    public bool? AllowAnonymousSubmissions { get; set; }
    public int? AnonymousRetentionDays { get; set; }
}

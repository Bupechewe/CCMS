namespace ComplaintManagement.Application.DTOs;

public class UpdateComplaintStatusRequest
{
    public string Status { get; set; } = string.Empty;
    public int? TargetStateId { get; set; }
    public string? Reason { get; set; }
    public string? ResolutionSummary { get; set; }
}

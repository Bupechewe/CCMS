namespace ComplaintManagement.Application.DTOs;

public sealed class UpdateComplaintPriorityRequest
{
    public string Priority { get; set; } = string.Empty;
    public string? Reason { get; set; }
}

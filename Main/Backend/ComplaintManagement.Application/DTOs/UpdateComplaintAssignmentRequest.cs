namespace ComplaintManagement.Application.DTOs;

public sealed class UpdateComplaintAssignmentRequest
{
    // Null explicitly unassigns the complaint.
    public int? AssignedToUserId { get; set; }
    public string? Reason { get; set; }
}

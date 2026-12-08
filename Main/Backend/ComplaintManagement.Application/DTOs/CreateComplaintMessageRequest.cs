namespace ComplaintManagement.Application.DTOs;

public sealed class CreateComplaintMessageRequest
{
    public string Body { get; set; } = string.Empty;

    // Staff may choose PublicReply or InternalNote. Complainants are always forced to ComplainantResponse.
    public string? MessageType { get; set; }
}

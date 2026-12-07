using System.ComponentModel.DataAnnotations;

namespace ComplaintManagement.Application.DTOs;

public sealed class CreateComplaintMessageRequest
{
    [Required, StringLength(5000, MinimumLength = 1)]
    public string Body { get; set; } = string.Empty;

    // Staff may choose PublicReply or InternalNote. Complainants are always forced to ComplainantResponse.
    [StringLength(30)]
    public string? MessageType { get; set; }
}

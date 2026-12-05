using System.ComponentModel.DataAnnotations;

namespace ComplaintManagement.Application.DTOs;

public sealed class ForgotPasswordRequest
{
    [Required]
    [EmailAddress]
    [StringLength(320)]
    public string Email { get; set; } = string.Empty;
}

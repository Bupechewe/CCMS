using System.ComponentModel.DataAnnotations;

namespace ComplaintManagement.Application.DTOs;

public sealed class RegisterRequest
{

    [Required]
[StringLength(200)]
public string FullName { get; set; } = string.Empty;
    [Required]
    [EmailAddress]
    [StringLength(320)]
    public string Email { get; set; } = string.Empty;
    // Email:
    // Required, valid email address, maximum 320 characters.
    [Required]
    [StringLength(128, MinimumLength = 12)]
    public string Password { get; set; } = string.Empty;
    // Password:
    // Required, minimum 12 characters.
    [Required]
    [Compare(nameof(Password))]
    public string ConfirmPassword { get; set; } = string.Empty;
    [StringLength(200)]
    public string? ContinueTo { get; set; }

    [StringLength(200)]
    public string? InvitationToken { get; set; }
}
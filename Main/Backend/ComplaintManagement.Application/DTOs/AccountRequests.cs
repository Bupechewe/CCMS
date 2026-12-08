namespace ComplaintManagement.Application.DTOs;

public sealed record UpdateProfile(string? FullName);

public sealed record ChangePassword(string? CurrentPassword, string? NewPassword);

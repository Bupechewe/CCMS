namespace ComplaintManagement.Application.DTOs;

public sealed record DeleteAccountRequest(string CurrentPassword);

public sealed record CancelDeletionRequest(string Email, string Password);

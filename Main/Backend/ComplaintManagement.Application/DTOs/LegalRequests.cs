namespace ComplaintManagement.Application.DTOs;

/// <param name="BasedOnVersion">The version that was on screen while editing; 0 when none was published.</param>
public sealed record PublishLegalTextRequest(string? Body, bool Confirmed, int BasedOnVersion);

namespace ComplaintManagement.Application.DTOs;

/// <param name="VersionKeys">The exact wordings that were shown and accepted.</param>
public sealed record AcceptTermsRequest(string[]? VersionKeys);

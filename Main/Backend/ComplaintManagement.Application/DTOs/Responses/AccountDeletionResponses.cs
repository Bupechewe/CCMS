namespace ComplaintManagement.Application.DTOs.Responses;

/// <summary>A duty the person has to hand over before the account can be deleted.</summary>
public sealed record DeletionBlocker(
    string Code, string Message, string? OrganizationName, IReadOnlyList<string> ComplaintReferences);

public sealed record AccountDeletionStatusResponse(int GraceDays, IReadOnlyList<DeletionBlocker> Blockers);

public sealed record AccountDeletionScheduledResponse(string Message, DateTime CancelBy);

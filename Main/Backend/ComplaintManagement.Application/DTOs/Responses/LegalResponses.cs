namespace ComplaintManagement.Application.DTOs.Responses;

public sealed record LegalDocumentResponse(string Kind, string VersionKey, int Version, string Body, bool IsDraft,
    DateTime? ConfirmedOn, string? OrganizationName, string SuspensionNotice);
public sealed record LegalHistoryItem(string Kind, int Version, DateTime ConfirmedOn, string ConfirmedBy);
public sealed record LegalSettingsResponse(LegalDocumentResponse Privacy, LegalDocumentResponse Terms,
    LegalHistoryItem[] History);

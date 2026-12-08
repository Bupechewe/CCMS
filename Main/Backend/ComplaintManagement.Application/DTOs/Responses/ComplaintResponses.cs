namespace ComplaintManagement.Application.DTOs.Responses;

public sealed record ComplaintCreatedResponse(int Id, string? PublicReference, int OrganizationId, int? CategoryId,
    int? DepartmentId, string Subject, string Status, DateTime SubmittedAt);

public sealed record PublicComplaintCreatedResponse(string? Reference, string Organization, int? CategoryId,
    int? DepartmentId, string Status, DateTime SubmittedAt, string SubmissionMode, string? GuestAccessToken,
    DateTime? GuestAccessExpiresAt);

public sealed record ComplaintMessageResponse(long Id, string MessageType, string Body, DateTime CreatedAt, string? Author);

public sealed record AttachmentResponse(long Id, string OriginalFileName, string ContentType, long SizeBytes,
    string? Sha256Hash, string Visibility, DateTime CreatedAt);

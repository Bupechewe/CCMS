namespace ComplaintManagement.Application.DTOs.Responses;

public sealed record SlaPolicyResponse(int Id, int OrganizationId, bool IsActive, int ResponseTargetMinutes,
    int ResolutionTargetMinutes, string TimeBasis, DateTime CreatedAt, DateTime UpdatedAt);

public sealed record OrganizationProfileResponse(string Name, string Slug, string? Description, string? Website,
    string? PublicContactEmail);

public sealed record PriorityOptionResponse(string Priority, string Label, string? Description, int DisplayOrder,
    bool IsActive);

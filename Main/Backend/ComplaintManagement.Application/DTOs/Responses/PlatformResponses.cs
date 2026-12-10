namespace ComplaintManagement.Application.DTOs.Responses;

// What platform administrators see: accounts and organizations. Nothing about any complaint's content.

public sealed record AdminPage<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

public sealed record AdminAccount(int Id, string FullName, string? Email, string Status, bool EmailConfirmed,
    bool IsPlatformAccount, bool IsPlatformAdmin, DateTime? LockedUntil, DateTime CreatedAt, DateTime? SuspendedAt);

public sealed record AdminAccountOrganization(int Id, string Name, string Role);

public sealed record AdminAccountDetail(AdminAccount Account, IReadOnlyList<AdminAccountOrganization> Organizations);

public sealed record AdminOrganization(int Id, string Name, string Slug, string Status, int MemberCount,
    DateTime CreatedAt, DateTime? SuspendedAt);

public sealed record AdminOwner(int Id, string FullName, string? Email);

public sealed record AdminOrganizationDetail(AdminOrganization Organization, IReadOnlyList<AdminOwner> Owners);

/// <summary>Counts only: what the next cleanup would delete once the organization is restored.</summary>
public sealed record RestorePreview(int AnonymousComplaints, int AttachmentFiles);

public sealed record AdminAuditPerson(int Id, string FullName, string? Email);

public sealed record AdminAuditEntry(long Id, string EventType, DateTime OccurredAt, AdminAuditPerson? Actor,
    AdminAuditPerson? Account, int? OrganizationId, string? OrganizationName, string? Reason, string? Details,
    string? IpAddress);

public sealed record AdminHealthCheck(string Name, string Status);

public sealed record AdminEmailHealth(bool DeliveryEnabled, int Pending, int Failed, DateTime? OldestPendingAt);

public sealed record AdminJob(string Name, bool Enabled, DateTime? LastRunAt, bool? LastRunSucceeded);

public sealed record AdminHealth(IReadOnlyList<AdminHealthCheck> Checks, AdminEmailHealth Email, IReadOnlyList<AdminJob> Jobs);

/// <summary>Counts for the administration overview. Nothing here comes from a complaint.</summary>
public sealed record AdminOverview(int TotalAccounts, int ActiveAccounts, int SuspendedAccounts,
    int TotalOrganizations, int SuspendedOrganizations, int PlatformAdministrators);

public sealed record AdminAdded(int Id, bool CodeSent);

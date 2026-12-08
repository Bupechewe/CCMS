namespace ComplaintManagement.Application.DTOs.Responses;

/// <summary>
/// One inbox entry. When <see cref="Available"/> is false the person can no longer see the complaint, and
/// nothing about it (title, reference, organization or identifiers) is returned.
/// </summary>
public sealed record AccountNotificationItem(
    long Id, string EventName, bool Available, string? Title, string? Reference, string? OrganizationName,
    DateTime CreatedAt, DateTime? ReadAt);

public sealed record AccountNotificationPage(
    IReadOnlyList<AccountNotificationItem> Items, bool HasMore, long? NextBeforeId);

public sealed record AccountUnreadCountResponse(int UnreadCount);

/// <summary>Where an opened notification leads: "complaint", "tracking" or "unavailable".</summary>
public sealed record OpenedNotificationResponse(
    long Id, DateTime ReadAt, string Destination, int? OrganizationId, int? ComplaintId, string? Reference);

public sealed record MarkAllReadResponse(int Updated);

public sealed record AccountNotificationPreferencesResponse(bool EmailEnabled, bool InAppEnabled, DateTime? UpdatedAt);

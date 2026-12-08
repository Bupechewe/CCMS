using ComplaintManagement.Application.Services.Accounts;
using ComplaintManagement.Application.Services.Activity;
using ComplaintManagement.Application.Services.Complaints;

namespace ComplaintManagement.Application.DTOs.Responses;

// The shapes of response bodies that services build straight from queries. The API documentation is
// generated from them, and ApiDocumentationTests compares them with real responses.

public sealed record MessageOnlyResponse(string Message);
public sealed record HealthResponse(string Status);
public sealed record DatabaseHealthResponse(string Database);

// Accounts
public sealed record AccountSummary(int Id, string FullName, string? Email);
public sealed record AccountResponse(int Id, string FullName, string? Email, bool EmailConfirmed, bool IsActive,
    AccountMembership[] Memberships, SuspendedOrganization[] SuspendedOrganizations, bool IsPlatformAdmin,
    bool MustChangePassword);
public sealed record BackupCodesResponse(string[] Codes);
public sealed record RegisteredResponse(string Message, string Email, bool EmailConfirmed);
public sealed record SignedInAccount(int Id, string FullName, string? Email, bool IsPlatformAdmin, bool MustChangePassword,
    bool TermsAcceptanceRequired);
public sealed record SignInResponse(string AccessToken, string TokenType, DateTime ExpiresAt, SignedInAccount User);

// Complaints
public sealed record ComplaintListItem(int Id, string Subject, string Description, string Status, DateTime SubmittedAt,
    DateTime? UpdatedAt, string? PublicReference, int? CategoryId, int? DepartmentId, int? AssignedToUserId,
    string? AssignedTo, string Priority, DateTime? ResolvedAt, int? ResolvedByUserId, string? ResolutionSummary,
    DateTime? ClosedAt, int? ClosedByUserId, DateTime? LastReopenedAt, int? LastReopenedByUserId,
    string? WorkflowState, string? LifecycleStage);
public sealed record AllowedTransition(int StateId, string Name, string? LifecycleStage, bool RequiresReason);
public sealed record ComplaintDetailResponse(int Id, int OrganizationId, string Subject, string Description,
    string Status, DateTime SubmittedAt, DateTime? UpdatedAt, int? SubmittedByUserId, bool IsAnonymous,
    DateTime? AnonymousContentPurgedAt, string? PublicReference, int? CategoryId, int? DepartmentId,
    int? AssignedToUserId, string? AssignedTo, string Priority, DateTime? ResolvedAt, int? ResolvedByUserId,
    string? ResolutionSummary, DateTime? ClosedAt, int? ClosedByUserId, DateTime? LastReopenedAt,
    int? LastReopenedByUserId, string? WorkflowState, string? LifecycleStage, bool CanTransition,
    bool CanChangePriority, bool CanAssign, bool CanWriteStaffMessages, bool CanWriteOwnMessages,
    AllowedTransition[] AllowedTransitions);
public sealed record AssignmentChangedResponse(int Id, int? AssignedToUserId, DateTime? UpdatedAt);
public sealed record StatusChangedResponse(int Id, string Status, int WorkflowStateId, string WorkflowState,
    string? LifecycleStage, string Priority, DateTime? ResolvedAt, int? ResolvedByUserId, string? ResolutionSummary,
    DateTime? ClosedAt, int? ClosedByUserId, DateTime? LastReopenedAt, int? LastReopenedByUserId, DateTime? UpdatedAt);
public sealed record PriorityChangedResponse(int Id, string Priority, DateTime? UpdatedAt);
public sealed record AssignmentHistoryItem(long Id, int? PreviousAssigneeUserId, string? PreviousAssignee,
    int? AssignedToUserId, string? AssignedTo, int AssignedByUserId, string? AssignedBy, string? Reason,
    DateTime OccurredAt);
public sealed record LifecycleHistoryItem(long Id, int? FromWorkflowStateId, string? FromState, int ToWorkflowStateId,
    string? ToState, int ActorUserId, string? Actor, string EventType, string? Reason, string? ResolutionSummary,
    DateTime OccurredAt);
public sealed record PriorityHistoryItem(long Id, string PreviousPriority, string NewPriority, int ChangedByUserId,
    string? ChangedBy, string? Reason, DateTime OccurredAt);
public sealed record ClassificationResponse(int Id, int OrganizationId, int? CategoryId, int? DepartmentId, bool Changed);
public sealed record CaseActivityResponse(int ComplaintId, int Limit, bool HasMore, string? NextCursor,
    ActivityItem[] Items);
public sealed record SlaEscalationItem(string DeadlineType, DateTime DueAt, DateTime EscalatedAt);
public sealed record SlaCycleItem(int Id, int CycleNumber, DateTime StartedAt, int ResponseTargetMinutes,
    int ResolutionTargetMinutes, DateTime ResponseDueAt, DateTime ResolutionDueAt, DateTime? FirstResponseAt,
    DateTime? ResolvedAt, DateTime? EndedAt, bool IsCurrent, bool ResponseOverdue, bool ResolutionOverdue,
    SlaEscalationItem[] Escalations);
public sealed record ComplaintSlaResponse(int OrganizationId, int ComplaintId, string TimeBasis, bool HasSla,
    SlaCycleItem[] Cycles);
public sealed record AttachmentListItem(long Id, string OriginalFileName, string ContentType, long SizeBytes,
    string? Sha256Hash, string Visibility, DateTime CreatedAt, int? UploadedByUserId, string? UploadedBy);
public sealed record PublicAttachmentListItem(long Id, string OriginalFileName, string ContentType, long SizeBytes,
    string? Sha256Hash, DateTime CreatedAt);

// Public tracking
public sealed record TrackedComplaintResponse(string? Reference, string Subject, DateTime SubmittedAt,
    DateTime? UpdatedAt, string Status);
public sealed record GuestComplaintResponse(string? PublicReference, string Subject, DateTime SubmittedAt,
    DateTime? UpdatedAt, string Status);
public sealed record TimelineEntry(string Kind, string? Status, string? Body, DateTime OccurredAt);
public sealed record TimelineResponse(string Subject, string Status, DateTime SubmittedAt, bool ReadOnly, string? NextCursor,
    TimelineEntry[] Items);
public sealed record SubmissionOptionsResponse(string Name, string? Description, string? Website,
    string? PublicContactEmail, bool AllowRegisteredSubmissions, bool AllowGuestSubmissions,
    bool AllowAnonymousSubmissions, int AnonymousRetentionDays, string TermsVersion);
public sealed record PublicChoice(int Id, string Name, string Code, string? Description);
public sealed record PublicChoicePage(int Page, int PageSize, int TotalCount, PublicChoice[] Items);
public sealed record InvitationPreviewResponse(string Organization, string Role, DateTime ExpiresAt, bool? MatchesAccount);

// Workspace
public sealed record QueueResponse(WorkItem[] Items, int Page, bool HasMore, string[] Statuses, DateTime AsOf);
public sealed record WorkspaceResponse(int Total, int Open, int InProgress, int Unassigned, int Urgent, int Completed,
    int Resolved, int Closed, int Overdue, int AwaitingReply, int NewAssignments, DateTime AsOf, WorkItem[] Focus,
    WorkItem[] Recent);
public sealed record WorkspaceEvent(string Key, string Kind, DateTime OccurredAt, int? ComplaintId, string? Subject);
public sealed record MyComplaintItem(int Id, string? Reference, string Subject, DateTime SubmittedAt,
    string Organization, DateTime? LastPublicReplyAt, string Status);
public sealed record MyComplaintsResponse(int Total, int Resolved, int Closed, int AwaitingReply,
    MyComplaintItem[] RecentReplies, MyComplaintItem[] Items, int Page, bool HasMore);

// Organization administration
public sealed record OrganizationDetailResponse(int Id, string Name, string Slug, string Role, DateTime JoinedAt,
    DateTimeOffset? SetupCompletedAt, DateTime CreatedAt);
public sealed record OrganizationCreatedResponse(int Id, string Name, string Slug, string Role, DateTime JoinedAt,
    bool AllowRegisteredSubmissions, DateTimeOffset? SetupCompletedAt, DateTime CreatedAt);
public sealed record SetupCompletedResponse(DateTimeOffset? SetupCompletedAt);
public sealed record SubmissionSettingsResponse(bool AllowRegisteredSubmissions, bool AllowGuestSubmissions,
    bool AllowAnonymousSubmissions, int AnonymousRetentionDays);
public sealed record ConfigurationItemResponse(int Id, string Name, string Code, string? Description, bool IsActive,
    DateTime CreatedAt);
public sealed record MemberResponse(int MembershipId, int UserId, string FullName, string? Email, string Role,
    bool IsActive, DateTime JoinedAt);
public sealed record MemberRoleChangedResponse(int MembershipId, int UserId, string PreviousRole, string Role);
public sealed record OwnershipTransferredResponse(int OrganizationId, int PreviousOwnerUserId, int NewOwnerUserId,
    string PreviousOwnerRole, string NewOwnerRole);
public sealed record InvitationSentResponse(string Message, DateTime ExpiresAt);
public sealed record InvitationItem(int Id, string Email, string Role, DateTime CreatedAt, DateTime ExpiresAt,
    DateTime? AcceptedAt, string Status);
public sealed record InvitationAcceptedResponse(string Message, int OrganizationId, string Role);
public sealed record WorkflowStateItem(int Id, string Name, string Code, bool IsInitial, bool IsFinal,
    string? LifecycleStage, int DisplayOrder);
public sealed record WorkflowTransitionItem(int Id, string Name, int FromStateId, string FromState, int ToStateId,
    string ToState);
public sealed record WorkflowDefinitionResponse(int Id, string Name, bool IsActive, bool IsPublished,
    bool IsCurrentIntake, DateTime CreatedAt, WorkflowStateItem[] States, WorkflowTransitionItem[] Transitions);
public sealed record WorkflowPublishedResponse(int Id, string Name, string InitialState);
public sealed record LifecycleStageChangedResponse(int Id, string Name, string Code, string? PreviousLifecycleStage,
    string? LifecycleStage);
public sealed record AuditEventItem(long Id, string EventType, int? ActorUserId, int? TargetUserId,
    int? TargetComplaintId, string? TargetEmail, DateTime OccurredAt, string? Details);
public sealed record AuditEventPage(int Page, int PageSize, int TotalCount, AuditEventItem[] Items);

// Notifications
public sealed record NotificationItem(long Id, int OrganizationId, int? ComplaintId, string EventType,
    DateTime CreatedAt, DateTime? ReadAt);
public sealed record NotificationPage(NotificationItem[] Items, bool HasMore, long? NextBeforeId);
public sealed record UnreadCountResponse(int OrganizationId, int UnreadCount);
public sealed record NotificationReadResponse(long Id, DateTime? ReadAt);
public sealed record NotificationPreferencesResponse(int OrganizationId, int UserId, bool EmailEnabled,
    bool InAppEnabled, DateTime? UpdatedAt);

// Reports
public sealed record NamedChoice(int Id, string Name);
public sealed record ReportFiltersResponse(string[] Statuses, string[] Priorities, NamedChoice[] Departments,
    NamedChoice[] Categories, NamedChoice[] Handlers);
public sealed record DeadlinePerformance(double? CompliancePercent, int Met, int Breached, int Pending,
    int EndedBeforeDeadline);
public sealed record SlaPerformance(int TotalCycles, int FirstResponsesRecorded, double? AverageHoursToFirstResponse,
    DeadlinePerformance Response, DeadlinePerformance Resolution);
public sealed record ResolutionPerformance(int ComplaintsWithFirstResolution, double? AverageHoursToFirstResolution,
    double? MedianHoursToFirstResolution, int ResolvedTransitionCount, int ReopenedTransitionCount);
public sealed record DailyCount(DateOnly Date, int Count);
public sealed record HandlerWorkload(int HandlerUserId, string HandlerName, int AssignedComplaints,
    int CurrentlyResolved, int CurrentlyClosed);
public sealed record StatusCount(string Status, int Count);
public sealed record PriorityCount(string Priority, int Count);
public sealed record CategoryCount(int? CategoryId, string? CategoryName, int Count);
public sealed record DepartmentCount(int? DepartmentId, string? DepartmentName, int Count, int OpenCount);
public sealed record ReportSummaryResponse(int OrganizationId, DateTime AsOf, DateOnly From, DateOnly To,
    string TimeZone, string Definition, int TotalComplaints, int OpenComplaints, int AssignedComplaints,
    int UnassignedComplaints, int EverResolvedComplaints, int CurrentlyResolvedComplaints,
    int CurrentlyClosedComplaints, int ReopenedComplaints, SlaPerformance SlaPerformance,
    ResolutionPerformance ResolutionPerformance, DailyCount[] DailySubmissionTrend, HandlerWorkload[] HandlerWorkload,
    StatusCount[] ByStatus, PriorityCount[] ByPriority, CategoryCount[] ByCategory, DepartmentCount[] ByDepartment);

namespace ComplaintManagement.Application.DTOs;

public sealed record PublishWorkflowRequest(
    int? ExpectedIntakeWorkflowId,
    bool UseStandard,
    string? Name,
    List<WorkflowStateDraft?>? States,
    List<WorkflowTransitionDraft?>? Transitions);

public sealed record WorkflowStateDraft(string? Key, string? Name, string? LifecycleStage, bool IsInitial);

public sealed record WorkflowTransitionDraft(string? FromKey, string? ToKey);

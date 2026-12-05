namespace ComplaintManagement.Domain.Entities;

public class WorkflowState
{
    public int Id { get; set; }

    public int WorkflowDefinitionId { get; set; }
    public WorkflowDefinition WorkflowDefinition { get; set; } = null!;

    public string Name { get; set; } = string.Empty;

    public string Code { get; set; } = string.Empty;

    public bool IsInitial { get; set; } = false;

    public bool IsFinal { get; set; } = false;

    /// <summary>Business meaning of this state: Active, Resolved, or Closed.</summary>
    public string LifecycleStage { get; set; } = "Active";

    public int DisplayOrder { get; set; } = 0;
}
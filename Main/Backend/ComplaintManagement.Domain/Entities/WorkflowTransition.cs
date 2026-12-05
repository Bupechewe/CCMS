namespace ComplaintManagement.Domain.Entities;

public class WorkflowTransition
{
    public int Id { get; set; }

    public int WorkflowDefinitionId { get; set; }
    public WorkflowDefinition WorkflowDefinition { get; set; } = null!;

    public int FromStateId { get; set; }
    public WorkflowState FromState { get; set; } = null!;

    public int ToStateId { get; set; }
    public WorkflowState ToState { get; set; } = null!;

    public string Name { get; set; } = string.Empty;
}
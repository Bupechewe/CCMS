namespace ComplaintManagement.Domain.Entities;

/// <summary>An account's progress through the first-use checklist of one of its roles.</summary>
public sealed class ChecklistProgress
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public string Role { get; set; } = string.Empty;
    /// <summary>Comma-separated step keys the person ticked. Steps the system can detect are not stored.</summary>
    public string CompletedSteps { get; set; } = string.Empty;
    public DateTime? DismissedAt { get; set; }
}

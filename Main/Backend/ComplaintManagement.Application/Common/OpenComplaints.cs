using ComplaintManagement.Domain.Entities;

namespace ComplaintManagement.Application.Common;

public static class OpenComplaints
{
    /// <summary>
    /// Complaints still being worked by this person: an active workflow state, or, without a workflow, neither
    /// resolved nor closed.
    /// </summary>
    public static IQueryable<Complaint> OpenAndAssignedTo(this IQueryable<Complaint> complaints, int userId) =>
        complaints.Where(c => c.AssignedToUserId == userId &&
            (c.CurrentState == null ? c.ResolvedAt == null && c.ClosedAt == null : c.CurrentState.LifecycleStage == "Active"));
}

namespace ComplaintManagement.Application.Interfaces;

/// <summary>
/// "Something changed" notices for connected browsers. They carry identifiers only; the browser fetches the
/// data through the normal API, where the access checks are.
/// </summary>
public interface ILiveSignals
{
    /// <summary>Hands the batch over and returns at once. It never fails the caller.</summary>
    void Publish(LiveSignalBatch batch);
}

/// <param name="Inboxes">Accounts whose unread count may have changed.</param>
/// <param name="Complaints">Complaints that changed.</param>
/// <param name="AccessChanged">Accounts whose sessions or group access must be checked again.</param>
public sealed record LiveSignalBatch(
    IReadOnlyCollection<int> Inboxes,
    IReadOnlyCollection<ComplaintChange> Complaints,
    IReadOnlyCollection<int> AccessChanged)
{
    public static LiveSignalBatch Inbox(int userId) => new([userId], [], []);
}

/// <param name="FormerAssigneeUserId">Set when the change moved the complaint away from this person.</param>
public sealed record ComplaintChange(int OrganizationId, int ComplaintId, int? FormerAssigneeUserId);

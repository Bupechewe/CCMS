using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Sla;

public static class ComplaintSlaService
{
    /// <summary>
    /// Queues the first SLA cycle for a newly saved complaint.
    /// The caller must save the changes and commit its existing
    /// complaint-submission transaction.
    /// </summary>
    /// <summary>
    /// Records the first public staff response for the current SLA cycle.
    /// The caller must save and commit in the message transaction.
    /// </summary>
    public static async Task RecordFirstResponseAsync(
        IApplicationDbContext db,
        int organizationId,
        int complaintId,
        DateTime respondedAt,
        CancellationToken ct)
    {
        // Update lock prevents simultaneous writers from reading
        // the same pending first-response state.
        var cycle = await db.ComplaintSlas
            .FromSql(
                $"SELECT * FROM [ComplaintSlas] WITH (UPDLOCK, HOLDLOCK) WHERE [OrganizationId] = {organizationId} AND [ComplaintId] = {complaintId} AND [EndedAt] IS NULL AND [FirstResponseAt] IS NULL")
            .OrderByDescending(s => s.CycleNumber)
            .FirstOrDefaultAsync(ct);

        if (cycle is null)
            return;

        cycle.FirstResponseAt = respondedAt;
    }

    /// <summary>
    /// Applies workflow changes to SLA cycles.
    /// Must execute inside the caller's complaint-row locked transaction.
    /// Does not save changes or commit the transaction.
    /// </summary>
    public static async Task ApplyWorkflowTransitionAsync(
        IApplicationDbContext db,
        Complaint complaint,
        bool reopening,
        bool resolving,
        DateTime occurredAt,
        CancellationToken ct)
    {
        var latestCycle = await db.ComplaintSlas
            .Where(s =>
                s.OrganizationId == complaint.OrganizationId &&
                s.ComplaintId == complaint.Id)
            .OrderByDescending(s => s.CycleNumber)
            .FirstOrDefaultAsync(ct);

        if (resolving)
        {
            if (latestCycle is not null &&
                latestCycle.EndedAt is null)
            {
                latestCycle.ResolvedAt = occurredAt;
                latestCycle.EndedAt = occurredAt;
            }

            return;
        }

        if (!reopening)
            return;

        // Preserve the completed cycle. A new cycle is created
        // only if there is currently an active SLA policy.
        var policy = await db.OrganizationSlaPolicies
            .AsNoTracking()
            .SingleOrDefaultAsync(p =>
                p.OrganizationId == complaint.OrganizationId &&
                p.IsActive, ct);

        if (policy is null)
            return;

        if (policy.ResponseTargetMinutes <= 0 ||
            policy.ResolutionTargetMinutes <
                policy.ResponseTargetMinutes ||
            policy.ResolutionTargetMinutes > 525600)
        {
            throw new InvalidOperationException(
                "The organization SLA policy has invalid targets.");
        }

        // Defensive check: never create another cycle while
        // a previous cycle remains active.
        if (latestCycle is not null &&
            latestCycle.EndedAt is null)
        {
            throw new InvalidOperationException(
                "Cannot reopen an SLA while another cycle is active.");
        }

        var nextCycle = latestCycle is null
            ? 1
            : checked(latestCycle.CycleNumber + 1);

        db.ComplaintSlas.Add(new ComplaintSla
        {
            OrganizationId = complaint.OrganizationId,
            ComplaintId = complaint.Id,
            PolicyId = policy.Id,
            CycleNumber = nextCycle,
            ResponseTargetMinutes =
                policy.ResponseTargetMinutes,
            ResolutionTargetMinutes =
                policy.ResolutionTargetMinutes,
            StartedAt = occurredAt,
            ResponseDueAt = occurredAt.AddMinutes(
                policy.ResponseTargetMinutes),
            ResolutionDueAt = occurredAt.AddMinutes(
                policy.ResolutionTargetMinutes)
        });
    }

    public static async Task QueueInitialCycleAsync(
        IApplicationDbContext db,
        Complaint complaint,
        CancellationToken ct)
    {
        if (complaint.Id <= 0 || complaint.OrganizationId <= 0)
            throw new InvalidOperationException(
                "Complaint must be persisted before creating its SLA.");

        var policy = await db.OrganizationSlaPolicies
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.OrganizationId == complaint.OrganizationId &&
                     p.IsActive,
                ct);

        if (policy is null)
            return;

        // Enforce valid targets even if policy data was changed
        // outside the API.
        if (policy.ResponseTargetMinutes <= 0 ||
            policy.ResolutionTargetMinutes <
                policy.ResponseTargetMinutes ||
            policy.ResolutionTargetMinutes > 525600)
        {
            throw new InvalidOperationException(
                "The organization SLA policy has invalid targets.");
        }

        var startedAt = complaint.SubmittedAt;

        db.ComplaintSlas.Add(new ComplaintSla
        {
            OrganizationId = complaint.OrganizationId,
            ComplaintId = complaint.Id,
            PolicyId = policy.Id,
            CycleNumber = 1,
            ResponseTargetMinutes = policy.ResponseTargetMinutes,
            ResolutionTargetMinutes = policy.ResolutionTargetMinutes,
            StartedAt = startedAt,
            ResponseDueAt = startedAt.AddMinutes(
                policy.ResponseTargetMinutes),
            ResolutionDueAt = startedAt.AddMinutes(
                policy.ResolutionTargetMinutes)
        });
    }
}

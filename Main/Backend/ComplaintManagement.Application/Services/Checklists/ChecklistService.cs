using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services.Platform;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Checklists;

/// <summary>
/// The first-use checklists of the signed-in account, one for each kind of role it holds. Everything is read and
/// written for that account only; no method takes another account's id from a request.
/// </summary>
public interface IChecklistService
{
    Task<IReadOnlyList<ChecklistResponse>> GetAsync(User user, CancellationToken ct);
    Task<ServiceResult> SetStepAsync(User user, string role, string step, bool done, CancellationToken ct);
    Task<ServiceResult> DismissAsync(User user, string role, CancellationToken ct);
    /// <summary>Shows the checklist again with the person's own ticks cleared.</summary>
    Task<ServiceResult> ReplayAsync(User user, string role, CancellationToken ct);
}

public sealed class ChecklistService(IApplicationDbContext db, TimeProvider clock) : IChecklistService
{
    public const string Complainant = "complainant";
    public const string Handler = "handler";
    public const string Staff = "staff";
    public const string OrganizationAdmin = "organization-admin";
    public const string PlatformAdmin = "platform-admin";

    private sealed record Step(string Key, string Title, string Help, bool Manual);

    private static readonly Step BackupCodes = new("backup-codes", "Save your recovery codes",
        "They get you back in if you lose access to your email. Create them in account settings.", false);

    private static readonly (string Role, string Title, Step[] Steps)[] Lists =
    [
        (Complainant, "Getting started",
        [
            BackupCodes,
            new("submit-complaint", "Submit a complaint", "Use an organization's complaint form.", false),
            new("follow-progress", "Follow your complaint", "My complaints shows replies and progress.", true)
        ]),
        (Handler, "Getting started as a handler",
        [
            new("open-queue", "Open your work queue", "It lists the complaints assigned to you.", true),
            new("reply", "Reply on an assigned complaint", "Complainants see public replies, not internal notes.", false),
            new("update-status", "Move a complaint forward", "Change its status as the work progresses.", false),
            BackupCodes
        ]),
        (Staff, "Getting started",
        [
            new("browse-queue", "Look through the queue", "See which complaints are shared with you.", true),
            new("open-complaint", "Open a complaint", "Read its details and history.", true),
            new("notification-settings", "Check your notification settings", "Choose what you want to hear about.", true),
            BackupCodes
        ]),
        (OrganizationAdmin, "Set up your organization",
        [
            new("complete-setup", "Finish the organization setup", "The setup tab walks through the essentials.", false),
            new("invite-colleague", "Invite a colleague", "Add people from the members tab.", false),
            new("confirm-legal-text", "Confirm your privacy and terms wording",
                "Replace the draft text with wording your organization has agreed.", false),
            new("submission-settings", "Choose who may submit", "Set the public submission options.", false)
        ]),
        (PlatformAdmin, "Getting started as a platform administrator",
        [
            BackupCodes,
            new("second-admin", "Add a second administrator", "So the platform is never left with only one.", false),
            new("check-health", "Check system health", "See that the background jobs and email are working.", true)
        ])
    ];

    public async Task<IReadOnlyList<ChecklistResponse>> GetAsync(User user, CancellationToken ct)
    {
        var (roles, administered) = await RolesAsync(user, ct);
        var saved = await db.ChecklistProgress.AsNoTracking().Where(p => p.UserId == user.Id)
            .ToDictionaryAsync(p => p.Role, ct);
        var detected = new Dictionary<string, bool>();
        var result = new List<ChecklistResponse>();
        foreach (var (role, title, steps) in Lists.Where(list => roles.Contains(list.Role)))
        {
            saved.TryGetValue(role, out var progress);
            var ticked = Ticked(progress);
            var items = new List<ChecklistStepResponse>();
            foreach (var step in steps)
            {
                bool done;
                if (step.Manual) done = ticked.Contains(step.Key);
                else if (!detected.TryGetValue(step.Key, out done))
                    detected[step.Key] = done = await DetectAsync(step.Key, user.Id, administered, ct);
                items.Add(new ChecklistStepResponse(step.Key, step.Title, step.Help, done, step.Manual));
            }
            result.Add(new ChecklistResponse(role, title, progress?.DismissedAt is not null, items));
        }
        return result;
    }

    public async Task<ServiceResult> SetStepAsync(User user, string role, string step, bool done, CancellationToken ct)
    {
        var (roles, _) = await RolesAsync(user, ct);
        var found = Lists.Where(list => list.Role == role && roles.Contains(role))
            .SelectMany(list => list.Steps).FirstOrDefault(s => s.Key == step);
        if (found is null) return ServiceResults.NotFound();
        if (!found.Manual)
            return ServiceResults.BadRequest(new { message = "This step is ticked automatically when it is done." });

        return await SaveAsync(user.Id, role, progress =>
        {
            var ticked = Ticked(progress);
            if (done) ticked.Add(step);
            else ticked.Remove(step);
            progress.CompletedSteps = string.Join(',', ticked.Order(StringComparer.Ordinal));
        }, ct);
    }

    public Task<ServiceResult> DismissAsync(User user, string role, CancellationToken ct) =>
        ChangeHeldAsync(user, role, progress => progress.DismissedAt ??= clock.GetUtcNow().UtcDateTime, ct);

    public Task<ServiceResult> ReplayAsync(User user, string role, CancellationToken ct) =>
        ChangeHeldAsync(user, role, progress =>
        {
            progress.DismissedAt = null;
            progress.CompletedSteps = string.Empty;
        }, ct);

    private async Task<ServiceResult> ChangeHeldAsync(
        User user, string role, Action<ChecklistProgress> change, CancellationToken ct) =>
        (await RolesAsync(user, ct)).Roles.Contains(role)
            ? await SaveAsync(user.Id, role, change, ct)
            : ServiceResults.NotFound();

    private async Task<ServiceResult> SaveAsync(
        int userId, string role, Action<ChecklistProgress> change, CancellationToken ct)
    {
        var progress = await db.ChecklistProgress.SingleOrDefaultAsync(p => p.UserId == userId && p.Role == role, ct);
        if (progress is null)
            db.ChecklistProgress.Add(progress = new ChecklistProgress { UserId = userId, Role = role });
        change(progress);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two first changes at the same moment; the unique index kept one row.
            return ServiceResults.Conflict(new { message = "The checklist changed. Try again." });
        }
        return ServiceResults.NoContent();
    }

    private static HashSet<string> Ticked(ChecklistProgress? progress) =>
        [.. (progress?.CompletedSteps ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries)];

    private async Task<(HashSet<string> Roles, List<int> Administered)> RolesAsync(User user, CancellationToken ct)
    {
        if (user.IsPlatformAccount) return ([PlatformAdmin], []);

        var memberships = await db.OrganizationMemberships.AsNoTracking()
            .Where(m => m.UserId == user.Id && m.IsActive && m.Organization.IsActive)
            .Select(m => new { m.OrganizationId, m.Role }).ToListAsync(ct);
        var roles = new HashSet<string>();
        var administered = new List<int>();
        foreach (var membership in memberships)
        {
            if (!OrganizationRole.TryNormalize(membership.Role, out var role)) continue;
            switch (role)
            {
                case OrganizationRole.Owner or OrganizationRole.Administrator:
                    roles.Add(OrganizationAdmin);
                    administered.Add(membership.OrganizationId);
                    break;
                case OrganizationRole.ComplaintHandler: roles.Add(Handler); break;
                case OrganizationRole.LegacyMember: roles.Add(Staff); break;
                default: roles.Add(Complainant); break;
            }
        }
        // An account that belongs to no organization is a member of the public.
        if (roles.Count == 0) roles.Add(Complainant);
        return (roles, administered);
    }

    private async Task<bool> DetectAsync(string step, int userId, List<int> administered, CancellationToken ct) => step switch
    {
        "backup-codes" => await db.BackupCodes.AnyAsync(c => c.UserId == userId, ct),
        "submit-complaint" => await db.Complaints.AnyAsync(c => c.SubmittedByUserId == userId, ct),
        "reply" => await db.ComplaintMessages.AnyAsync(m => m.AuthorUserId == userId &&
            db.Complaints.Any(c => c.Id == m.ComplaintId && c.SubmittedByUserId != userId), ct),
        "update-status" => await db.ComplaintLifecycleHistory.AnyAsync(h => h.ActorUserId == userId, ct),
        "complete-setup" => await db.Organizations.AnyAsync(
            o => administered.Contains(o.Id) && o.SetupCompletedAt != null, ct),
        "invite-colleague" => await db.OrganizationInvitations.AnyAsync(
            i => administered.Contains(i.OrganizationId) && i.InvitedByUserId == userId, ct),
        "confirm-legal-text" => await db.LegalDocuments.AnyAsync(d => administered.Contains(d.OrganizationId), ct),
        "submission-settings" => await db.OrganizationAuditEvents.AnyAsync(e =>
            administered.Contains(e.OrganizationId) && e.EventType == "ComplaintSubmissionSettingsUpdated", ct),
        "second-admin" => await PlatformAdminAccounts.Active(db).CountAsync(ct) > 1,
        _ => false
    };
}

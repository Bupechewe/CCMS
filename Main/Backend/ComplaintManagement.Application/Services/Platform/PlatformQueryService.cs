using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Platform;

/// <summary>
/// What platform administrators can read. Every query selects named account and organization fields; no
/// complaint subject, description, message or file name is ever selected here.
/// </summary>
public interface IPlatformQueryService
{
    Task<ServiceResult> AccountsAsync(string? search, int page, int pageSize, CancellationToken ct);
    Task<ServiceResult> AccountAsync(int id, CancellationToken ct);
    Task<ServiceResult> OrganizationsAsync(string? search, int page, int pageSize, CancellationToken ct);
    Task<ServiceResult> OrganizationAsync(int id, CancellationToken ct);
    Task<ServiceResult> RestorePreviewAsync(int organizationId, DateTime? anonymousDueBy, DateTime? attachmentsDeletedBefore, CancellationToken ct);
    Task<ServiceResult> AdminsAsync(CancellationToken ct);
    Task<ServiceResult> AuditAsync(int? userId, int? organizationId, int page, int pageSize, CancellationToken ct);
    Task<ServiceResult> OverviewAsync(CancellationToken ct);
    Task<AdminEmailHealth> EmailHealthAsync(bool deliveryEnabled, CancellationToken ct);
}

public sealed class PlatformQueryService(IApplicationDbContext db, TimeProvider clock) : IPlatformQueryService
{
    public const int DefaultPageSize = 20;
    public const int MaximumPageSize = 100;

    public async Task<ServiceResult> AccountsAsync(string? search, int page, int pageSize, CancellationToken ct)
    {
        if (!ValidPaging(page, pageSize) || search?.Length > 200) return InvalidQuery();
        var query = db.Users.AsNoTracking();
        if (search?.Trim() is { Length: > 0 } term)
            query = query.Where(u => u.FullName.Contains(term) || (u.Email != null && u.Email.Contains(term)));

        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(u => u.FullName).ThenBy(u => u.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return ServiceResults.Ok(new AdminPage<AdminAccount>(await ToAccountsAsync(rows, ct), page, pageSize, total));
    }

    public async Task<ServiceResult> AccountAsync(int id, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return ServiceResults.NotFound();
        var organizations = await db.OrganizationMemberships.AsNoTracking()
            .Where(m => m.UserId == id && m.IsActive)
            .OrderBy(m => m.Organization.Name)
            .Select(m => new AdminAccountOrganization(m.OrganizationId, m.Organization.Name, m.Role))
            .ToListAsync(ct);
        return ServiceResults.Ok(new AdminAccountDetail((await ToAccountsAsync([user], ct))[0], organizations));
    }

    public async Task<ServiceResult> OrganizationsAsync(string? search, int page, int pageSize, CancellationToken ct)
    {
        if (!ValidPaging(page, pageSize) || search?.Length > 200) return InvalidQuery();
        var query = db.Organizations.AsNoTracking();
        if (search?.Trim() is { Length: > 0 } term)
            query = query.Where(o => o.Name.Contains(term) || o.Slug.Contains(term));

        var total = await query.CountAsync(ct);
        var rows = await Project(query.OrderBy(o => o.Name).ThenBy(o => o.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)).ToListAsync(ct);
        return ServiceResults.Ok(new AdminPage<AdminOrganization>(rows.Select(ToOrganization).ToList(), page, pageSize, total));
    }

    public async Task<ServiceResult> OrganizationAsync(int id, CancellationToken ct)
    {
        var row = await Project(db.Organizations.AsNoTracking().Where(o => o.Id == id)).SingleOrDefaultAsync(ct);
        if (row is null) return ServiceResults.NotFound();
        var owners = await db.OrganizationMemberships.AsNoTracking()
            .Where(m => m.OrganizationId == id && m.IsActive && m.Role == OrganizationRole.Owner)
            .OrderBy(m => m.User.FullName)
            .Select(m => new AdminOwner(m.UserId, m.User.FullName, m.User.Email))
            .ToListAsync(ct);
        return ServiceResults.Ok(new AdminOrganizationDetail(ToOrganization(row), owners));
    }

    public async Task<ServiceResult> RestorePreviewAsync(
        int organizationId, DateTime? anonymousDueBy, DateTime? attachmentsDeletedBefore, CancellationToken ct)
    {
        if (!await db.Organizations.AnyAsync(o => o.Id == organizationId, ct)) return ServiceResults.NotFound();

        var due = db.Complaints.AsNoTracking().Where(c => c.OrganizationId == organizationId && c.IsAnonymous &&
            c.AnonymousContentPurgedAt == null && anonymousDueBy != null &&
            c.SubmittedAt.AddDays(c.Organization.AnonymousRetentionDays) <= anonymousDueBy);
        var anonymous = await due.CountAsync(ct);
        var files = await db.ComplaintAttachments.AsNoTracking()
            .Where(a => a.OrganizationId == organizationId && a.StorageKey != null && a.PurgedAt == null &&
                (due.Any(c => c.Id == a.ComplaintId) ||
                 (attachmentsDeletedBefore != null && a.DeletedAt != null &&
                    (a.DeletedAt <= attachmentsDeletedBefore ||
                     db.Complaints.Any(c => c.Id == a.ComplaintId && c.AnonymousContentPurgedAt != null)))))
            .CountAsync(ct);
        return ServiceResults.Ok(new RestorePreview(anonymous, files));
    }

    public async Task<ServiceResult> AdminsAsync(CancellationToken ct)
    {
        var ids = PlatformRoles.AdminUserIds(db);
        var rows = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .OrderBy(u => u.FullName).ThenBy(u => u.Id).ToListAsync(ct);
        return ServiceResults.Ok(await ToAccountsAsync(rows, ct));
    }

    public async Task<ServiceResult> AuditAsync(int? userId, int? organizationId, int page, int pageSize, CancellationToken ct)
    {
        if (!ValidPaging(page, pageSize)) return InvalidQuery();
        var query = db.AccountAuditEvents.AsNoTracking();
        if (userId is { } user) query = query.Where(a => a.UserId == user || a.ActorUserId == user);
        if (organizationId is { } organization) query = query.Where(a => a.OrganizationId == organization);

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(a => a.OccurredAt).ThenByDescending(a => a.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        var peopleIds = rows.SelectMany(a => new[] { a.UserId, a.ActorUserId }).OfType<int>().Distinct().ToList();
        var people = await db.Users.AsNoTracking().Where(u => peopleIds.Contains(u.Id))
            .Select(u => new AdminAuditPerson(u.Id, u.FullName, u.Email)).ToDictionaryAsync(p => p.Id, ct);
        var organizationIds = rows.Select(a => a.OrganizationId).OfType<int>().Distinct().ToList();
        var organizations = await db.Organizations.AsNoTracking().Where(o => organizationIds.Contains(o.Id))
            .Select(o => new { o.Id, o.Name }).ToDictionaryAsync(o => o.Id, o => o.Name, ct);

        var items = rows.Select(a => new AdminAuditEntry(a.Id, a.EventType, Utc(a.OccurredAt),
            a.ActorUserId is { } actor ? people.GetValueOrDefault(actor) : null,
            a.UserId is { } account ? people.GetValueOrDefault(account) : null,
            a.OrganizationId, a.OrganizationId is { } id ? organizations.GetValueOrDefault(id) : null,
            a.Reason, a.Details, a.IpAddress)).ToList();
        return ServiceResults.Ok(new AdminPage<AdminAuditEntry>(items, page, pageSize, total));
    }

    public async Task<ServiceResult> OverviewAsync(CancellationToken ct)
    {
        // Counts computed in the database from the account and organization tables only. Deleted (anonymized)
        // accounts are left out. No complaint table is read.
        var accounts = await db.Users.AsNoTracking().Where(u => u.AnonymizedAt == null)
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Total = g.Count(),
                Active = g.Count(u => u.IsActive && u.SuspendedAt == null),
                Suspended = g.Count(u => u.SuspendedAt != null)
            }).SingleOrDefaultAsync(ct);
        var organizations = await db.Organizations.AsNoTracking()
            .GroupBy(_ => 1)
            .Select(g => new { Total = g.Count(), Suspended = g.Count(o => o.SuspendedAt != null) })
            .SingleOrDefaultAsync(ct);
        var administrators = await PlatformRoles.AdminUserIds(db).Distinct().CountAsync(ct);
        return ServiceResults.Ok(new AdminOverview(accounts?.Total ?? 0, accounts?.Active ?? 0, accounts?.Suspended ?? 0,
            organizations?.Total ?? 0, organizations?.Suspended ?? 0, administrators));
    }

    public async Task<AdminEmailHealth> EmailHealthAsync(bool deliveryEnabled, CancellationToken ct)
    {
        var outbox = db.NotificationOutboxMessages.AsNoTracking();
        var waiting = outbox.Where(n => n.SentAt == null && n.FailedAt == null);
        var pending = await waiting.CountAsync(ct);
        // Messages that were deliberately not sent, such as a preference turned off, are not delivery failures.
        var failed = await outbox.CountAsync(n => n.FailedAt != null && n.LastErrorCode == "DeliveryAttemptsExhausted", ct);
        var oldest = await waiting.Select(n => (DateTime?)n.CreatedAt).MinAsync(ct);
        return new AdminEmailHealth(deliveryEnabled, pending, failed, oldest is { } value ? Utc(value) : null);
    }

    private sealed record OrganizationRow(int Id, string Name, string Slug, bool IsActive, int Members,
        DateTime CreatedAt, DateTime? SuspendedAt);

    private IQueryable<OrganizationRow> Project(IQueryable<Organization> query) => query.Select(o => new OrganizationRow(
        o.Id, o.Name, o.Slug, o.IsActive,
        db.OrganizationMemberships.Count(m => m.OrganizationId == o.Id && m.IsActive), o.CreatedAt, o.SuspendedAt));

    private static AdminOrganization ToOrganization(OrganizationRow o) => new(o.Id, o.Name, o.Slug,
        o.SuspendedAt != null ? "Suspended" : o.IsActive ? "Active" : "Deactivated",
        o.Members, Utc(o.CreatedAt), o.SuspendedAt is { } at ? Utc(at) : null);

    private async Task<List<AdminAccount>> ToAccountsAsync(List<User> users, CancellationToken ct)
    {
        var ids = users.Select(u => u.Id).ToList();
        var admins = await PlatformRoles.AdminUserIds(db).Where(id => ids.Contains(id)).ToListAsync(ct);
        var now = clock.GetUtcNow();
        return users.Select(u => new AdminAccount(u.Id, u.FullName, u.Email,
            u.AnonymizedAt != null ? "Deleted" : u.DeletionRequestedAt != null ? "Deletion pending" :
                u.SuspendedAt != null ? "Suspended" : !u.IsActive ? "Deactivated" : !u.EmailConfirmed ? "Unverified" : "Active",
            u.EmailConfirmed, u.IsPlatformAccount, admins.Contains(u.Id),
            u.LockoutEnd > now ? u.LockoutEnd.Value.UtcDateTime : null,
            Utc(u.CreatedAt), u.SuspendedAt is { } at ? Utc(at) : null)).ToList();
    }

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static bool ValidPaging(int page, int pageSize) => page is >= 1 and <= 100_000 && pageSize is >= 1 and <= MaximumPageSize;

    private static ServiceResult InvalidQuery() => ServiceResults.BadRequest(new { message = "Invalid search or page." });
}

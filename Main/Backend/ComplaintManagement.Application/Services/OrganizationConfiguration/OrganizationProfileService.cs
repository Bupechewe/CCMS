using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Net.Mail;
using System.Security.Claims;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.OrganizationConfiguration;

public sealed record ProfileRequest(string? Name, string? Description, string? Website, string? PublicContactEmail);

public sealed record PriorityOptionRequest(string? Priority, string? Label, string? Description, int? DisplayOrder, bool? IsActive);

public interface IOrganizationProfileService
{
    Task<ServiceResult> GetProfileAsync(RequestContext ctx, int organizationId, CancellationToken ct);
    Task<ServiceResult> UpdateProfileAsync(RequestContext ctx, int organizationId, ProfileRequest request, CancellationToken ct);
    Task<ServiceResult> GetPriorityOptionsAsync(RequestContext ctx, int organizationId, CancellationToken ct);
    Task<ServiceResult> UpdatePriorityOptionsAsync(RequestContext ctx, int organizationId, PriorityOptionRequest?[] requests, CancellationToken ct);
}

public sealed class OrganizationProfileService(IApplicationDbContext db) : IOrganizationProfileService
{
    public async Task<ServiceResult> GetProfileAsync(RequestContext ctx, int organizationId, CancellationToken ct)
    {
        var member = await GetMemberAsync(organizationId, ctx.User, db, ct);
        return CanManage(member) ? ServiceResults.Ok(Profile(member!.Organization)) : ServiceResults.Forbid();
    }

    public async Task<ServiceResult> UpdateProfileAsync(RequestContext ctx, int organizationId, ProfileRequest request, CancellationToken ct)
    {
        if (!CanManage(await GetMemberAsync(organizationId, ctx.User, db, ct)))
            return ServiceResults.Forbid();

        var name = request.Name?.Trim() ?? "";
        if (name.Length is < 2 or > 200)
            return Invalid("Name must contain 2 to 200 characters.");
        var changes = new CreateOrganizationRequest
        {
            Description = request.Description, Website = request.Website, PublicContactEmail = request.PublicContactEmail
        };
        var profileError = ValidateOptionalProfile(changes);

        if (profileError is not null) return profileError;

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        var member = await GetMemberAsync(organizationId, ctx.User, db, ct);
        if (organization is null || !CanManage(member))
            return ServiceResults.Forbid();

        organization.Name = name;
        organization.Description = changes.Description;
        organization.Website = changes.Website;
        organization.PublicContactEmail = changes.PublicContactEmail;
        RecordAudit(db, member!, "OrganizationProfileUpdated");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResults.Ok(Profile(organization));
    }

    public async Task<ServiceResult> GetPriorityOptionsAsync(RequestContext ctx, int organizationId, CancellationToken ct)
    {
        var member = await GetMemberAsync(organizationId, ctx.User, db, ct);
        if (member is null ||
            (!OrganizationRolePermissions.HasPermission(member.Role, OrganizationPermission.ViewOrganizationComplaints) &&
             !OrganizationRolePermissions.HasPermission(member.Role, OrganizationPermission.ViewAssignedComplaints)))
            return ServiceResults.Forbid();

        var saved = await db.OrganizationPriorityOptions.AsNoTracking()
            .Where(option => option.OrganizationId == organizationId)
            .ToDictionaryAsync(option => option.Priority, ct);
        var options = ComplaintPriority.Levels.Select((level, index) =>
            saved.GetValueOrDefault(level) ?? new OrganizationPriorityOption
            {
                Priority = level, Label = level, DisplayOrder = index + 1, IsActive = true
            });
        return ServiceResults.Ok(PriorityOptions(options));
    }

    public async Task<ServiceResult> UpdatePriorityOptionsAsync(RequestContext ctx, int organizationId, PriorityOptionRequest?[] requests, CancellationToken ct)
    {
        if (!CanManage(await GetMemberAsync(organizationId, ctx.User, db, ct)))
            return ServiceResults.Forbid();

        if (requests.Length != ComplaintPriority.Levels.Count)
            return Invalid("Supply all four priority levels.");
        var options = new Dictionary<string, OrganizationPriorityOption>(StringComparer.Ordinal);
        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var displayOrders = new HashSet<int>();
        foreach (var request in requests)
        {
            if (request is null || !ComplaintPriority.TryNormalize(request.Priority, out var priority) ||
                options.ContainsKey(priority))
                return Invalid("Supply each priority level once.");
            var label = request.Label?.Trim() ?? "";
            var description = OptionalText(request.Description);
            if (label.Length is < 1 or > 50 || !labels.Add(label))
                return Invalid("Each priority needs a unique name of up to 50 characters.");
            if (description?.Length > 250)
                return Invalid("Priority descriptions must contain 250 characters or fewer.");
            if (request.DisplayOrder is not int order || order < 1 ||
                order > ComplaintPriority.Levels.Count || !displayOrders.Add(order))
                return Invalid("Use each display position from 1 to 4 once.");
            if (request.IsActive is not bool enabled || (priority == ComplaintPriority.Normal && !enabled))
                return Invalid("Set the active state for each priority. Normal is the intake default and must stay active.");

            options.Add(priority, new OrganizationPriorityOption
            {
                OrganizationId = organizationId, Priority = priority, Label = label,
                Description = description, DisplayOrder = order, IsActive = enabled
            });
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        var member = await GetMemberAsync(organizationId, ctx.User, db, ct);
        if (organization is null || !CanManage(member))
            return ServiceResults.Forbid();

        var saved = await db.OrganizationPriorityOptions
            .Where(option => option.OrganizationId == organizationId)
            .ToDictionaryAsync(option => option.Priority, ct);
        foreach (var option in options.Values)
        {
            if (saved.TryGetValue(option.Priority, out var existing))
            {
                existing.Label = option.Label;
                existing.Description = option.Description;
                existing.DisplayOrder = option.DisplayOrder;
                existing.IsActive = option.IsActive;
            }
            else
                db.OrganizationPriorityOptions.Add(option);
        }
        RecordAudit(db, member!, "OrganizationPriorityOptionsUpdated");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResults.Ok(PriorityOptions(options.Values));
    }

    internal static ServiceResult? ValidateOptionalProfile(CreateOrganizationRequest changes)
    {
        var description = OptionalText(changes.Description);
        var website = OptionalText(changes.Website);
        var email = OptionalText(changes.PublicContactEmail);
        if (description?.Length > 1000)
            return Invalid("Description must contain 1000 characters or fewer.");
        if (website is not null && (website.Length > 500 ||
            website.Contains('\\') || website.Any(char.IsControl) ||
            !Uri.TryCreate(website, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http") || uri.Host.Length == 0 || uri.UserInfo.Length != 0))
            return Invalid("Enter an HTTP or HTTPS website address of up to 500 characters.");
        if (email is not null && (email.Length > 320 || email.Any(char.IsControl) ||
            !MailAddress.TryCreate(email, out var address) || address.Address != email ||
            !address.Host.Contains('.')))
            return Invalid("Enter a valid public contact email address of up to 320 characters.");

        changes.Description = description;
        changes.Website = website;
        changes.PublicContactEmail = email;
        return null;
    }

    private static async Task<OrganizationMembership?> GetMemberAsync(
        int organizationId, ClaimsPrincipal principal, IApplicationDbContext db, CancellationToken ct)
    {
        var id = principal.FindFirstValue("sub");
        if (!int.TryParse(id, out var userId))
            return null;
        return await db.OrganizationMemberships.AsNoTracking().Include(m => m.Organization)
            .SingleOrDefaultAsync(m => m.OrganizationId == organizationId && m.UserId == userId &&
                m.IsActive && m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);
    }

    private static bool CanManage(OrganizationMembership? member) =>
        OrganizationRolePermissions.HasPermission(member?.Role, OrganizationPermission.ManageOrganization);

    private static object Profile(Organization organization) => new
    {
        organization.Name, organization.Slug, organization.Description, organization.Website, organization.PublicContactEmail
    };

    private static object PriorityOptions(IEnumerable<OrganizationPriorityOption> options) =>
        options.OrderBy(option => option.DisplayOrder)
            .Select(option => new { option.Priority, option.Label, option.Description, option.DisplayOrder, option.IsActive })
            .ToArray();

    private static string? OptionalText(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static ServiceResult Invalid(string message) => ServiceResults.BadRequest(new { message });

    private static void RecordAudit(IApplicationDbContext db, OrganizationMembership member, string eventType) =>
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = member.OrganizationId, ActorUserId = member.UserId,
            EventType = eventType, OccurredAt = DateTime.UtcNow
        });
}

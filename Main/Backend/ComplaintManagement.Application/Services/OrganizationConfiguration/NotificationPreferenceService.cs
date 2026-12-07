using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Security.Claims;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.OrganizationConfiguration;

public sealed record UpdateNotificationPreferencesRequest(
        bool EmailEnabled,
        bool InAppEnabled);

public interface INotificationPreferenceService
{
    Task<ServiceResult> GetPreferencesAsync(RequestContext ctx, int organizationId, CancellationToken ct);
    Task<ServiceResult> UpdatePreferencesAsync(RequestContext ctx, int organizationId, UpdateNotificationPreferencesRequest request, CancellationToken ct);
}

public sealed class NotificationPreferenceService(IApplicationDbContext db) : INotificationPreferenceService
{
    public async Task<ServiceResult> GetPreferencesAsync(RequestContext ctx, int organizationId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId))
            return ServiceResults.Unauthorized();

        if (!await HasActiveMembershipAsync(
                db, organizationId, userId, ct))
            return ServiceResults.Forbid();

        var preference = await db.UserNotificationPreferences
            .AsNoTracking()
            .SingleOrDefaultAsync(p =>
                p.OrganizationId == organizationId &&
                p.UserId == userId, ct);

        return ServiceResults.Ok(new
        {
            OrganizationId = organizationId,
            UserId = userId,
            EmailEnabled = preference?.EmailEnabled ?? true,
            InAppEnabled = preference?.InAppEnabled ?? true,
            UpdatedAt = preference?.UpdatedAt
        });
    }

    public async Task<ServiceResult> UpdatePreferencesAsync(RequestContext ctx, int organizationId, UpdateNotificationPreferencesRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId))
            return ServiceResults.Unauthorized();

        if (!await HasActiveMembershipAsync(
                db, organizationId, userId, ct))
            return ServiceResults.Forbid();

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, ct);

        var preference = await db.UserNotificationPreferences
            .FromSql(
                $"SELECT * FROM [UserNotificationPreferences] WITH (UPDLOCK, HOLDLOCK) WHERE [OrganizationId] = {organizationId} AND [UserId] = {userId}")
            .SingleOrDefaultAsync(ct);

        var now = DateTime.UtcNow;

        if (preference is null)
        {
            preference = new UserNotificationPreference
            {
                OrganizationId = organizationId,
                UserId = userId,
                EmailEnabled = request.EmailEnabled,
                InAppEnabled = request.InAppEnabled,
                UpdatedAt = now
            };

            db.UserNotificationPreferences.Add(preference);
        }
        else
        {
            preference.EmailEnabled = request.EmailEnabled;
            preference.InAppEnabled = request.InAppEnabled;
            preference.UpdatedAt = now;
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return ServiceResults.Ok(new
        {
            OrganizationId = organizationId,
            UserId = userId,
            preference.EmailEnabled,
            preference.InAppEnabled,
            preference.UpdatedAt
        });
    }

    private static bool TryGetUserId(
        ClaimsPrincipal principal,
        out int userId)
    {
        return int.TryParse(
            principal.FindFirstValue("sub"),
            out userId);
    }

    private static Task<bool> HasActiveMembershipAsync(
        IApplicationDbContext db,
        int organizationId,
        int userId,
        CancellationToken ct)
    {
        return db.OrganizationMemberships
            .AsNoTracking()
            .AnyAsync(m =>
                m.OrganizationId == organizationId &&
                m.UserId == userId &&
                m.IsActive &&
                m.Organization.IsActive &&
                m.User.IsActive &&
                m.User.EmailConfirmed, ct);
    }
}

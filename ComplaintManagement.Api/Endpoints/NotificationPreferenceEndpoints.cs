using System.Data;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Endpoints;

public static class NotificationPreferenceEndpoints
{
    public sealed record UpdateNotificationPreferencesRequest(
        bool EmailEnabled,
        bool InAppEnabled);

    public static void MapNotificationPreferenceEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(
            "/api/organizations/{organizationId:int}/notifications/preferences")
            .RequireAuthorization()
            .WithTags("Notification Preferences");

        group.MapGet("/", GetPreferencesAsync);
        group.MapPut("/", UpdatePreferencesAsync);
    }

    private static bool TryGetUserId(
        ClaimsPrincipal principal,
        out int userId)
    {
        return int.TryParse(
            principal.FindFirstValue(JwtRegisteredClaimNames.Sub),
            out userId);
    }

    private static Task<bool> HasActiveMembershipAsync(
        ComplaintDbContext db,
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

    private static async Task<IResult> GetPreferencesAsync(
        int organizationId,
        ClaimsPrincipal principal,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        if (!TryGetUserId(principal, out var userId))
            return Results.Unauthorized();

        if (!await HasActiveMembershipAsync(
                db, organizationId, userId, ct))
            return Results.Forbid();

        var preference = await db.UserNotificationPreferences
            .AsNoTracking()
            .SingleOrDefaultAsync(p =>
                p.OrganizationId == organizationId &&
                p.UserId == userId, ct);

        return Results.Ok(new
        {
            OrganizationId = organizationId,
            UserId = userId,
            EmailEnabled = preference?.EmailEnabled ?? true,
            InAppEnabled = preference?.InAppEnabled ?? true,
            UpdatedAt = preference?.UpdatedAt
        });
    }

    private static async Task<IResult> UpdatePreferencesAsync(
        int organizationId,
        UpdateNotificationPreferencesRequest request,
        ClaimsPrincipal principal,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        if (!TryGetUserId(principal, out var userId))
            return Results.Unauthorized();

        if (!await HasActiveMembershipAsync(
                db, organizationId, userId, ct))
            return Results.Forbid();

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, ct);

        var preference = await db.UserNotificationPreferences
            .FromSqlInterpolated(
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

        return Results.Ok(new
        {
            OrganizationId = organizationId,
            UserId = userId,
            preference.EmailEnabled,
            preference.InAppEnabled,
            preference.UpdatedAt
        });
    }
}

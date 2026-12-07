using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Data;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class NotificationPreferenceController : ControllerBase
{
    public sealed record UpdateNotificationPreferencesRequest(
        bool EmailEnabled,
        bool InAppEnabled);



    private static bool TryGetUserId(
        ClaimsPrincipal principal,
        out int userId)
    {
        return int.TryParse(
            principal.FindFirstValue(JwtRegisteredClaimNames.Sub),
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

    [HttpGet("organizations/{organizationId:int}/notifications/preferences/")]
    public async Task<IResult> GetPreferencesAsync(int organizationId, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var userId))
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

    [HttpPut("organizations/{organizationId:int}/notifications/preferences/")]
    public async Task<IResult> UpdatePreferencesAsync(int organizationId, [FromBody] UpdateNotificationPreferencesRequest request, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var userId))
            return Results.Unauthorized();

        if (!await HasActiveMembershipAsync(
                db, organizationId, userId, ct))
            return Results.Forbid();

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

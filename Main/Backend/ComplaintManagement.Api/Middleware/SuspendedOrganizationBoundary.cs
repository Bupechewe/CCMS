using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ComplaintManagement.Api.Errors;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Middleware;

/// <summary>
/// The services already refuse a suspended organization. This gives its own members the reason instead of a
/// bare refusal; other people get the same answer as before and learn nothing.
/// </summary>
internal static class SuspendedOrganizationBoundary
{
    internal static async Task InvokeAsync(HttpContext http, RequestDelegate next)
    {
        if (int.TryParse(http.User.FindFirstValue(JwtRegisteredClaimNames.Sub), out var userId) &&
            int.TryParse(http.Request.RouteValues["organizationId"]?.ToString(), out var organizationId))
        {
            var db = http.RequestServices.GetRequiredService<IApplicationDbContext>();
            if (await db.OrganizationMemberships.AsNoTracking().AnyAsync(m =>
                    m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
                    m.Organization.SuspendedAt != null, http.RequestAborted))
            {
                await new ApiError(403, OrganizationSuspension.Code, OrganizationSuspension.StaffMessage)
                    .ExecuteAsync(http);
                return;
            }
        }

        await next(http);
    }
}

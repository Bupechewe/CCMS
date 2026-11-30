using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ComplaintManagement.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Security;

internal static class OrganizationComplaintBoundary
{
    internal static async Task InvokeAsync(HttpContext http, RequestDelegate next)
    {
        if (int.TryParse(http.User.FindFirstValue(JwtRegisteredClaimNames.Sub), out var userId) &&
            int.TryParse(http.Request.RouteValues["organizationId"]?.ToString(), out var organizationId) &&
            int.TryParse(http.Request.RouteValues["complaintId"]?.ToString(), out var complaintId))
        {
            var db = http.RequestServices.GetRequiredService<ComplaintDbContext>();
            var blockChanges = !HttpMethods.IsGet(http.Request.Method);
            var blocked = await db.Complaints.AsNoTracking().AnyAsync(c =>
                c.Id == complaintId && c.OrganizationId == organizationId &&
                (c.SubmittedByUserId == userId || (blockChanges && c.AnonymousContentPurgedAt != null)),
                http.RequestAborted);
            if (blocked)
            {
                await Results.Forbid().ExecuteAsync(http);
                return;
            }
        }

        await next(http);
    }
}

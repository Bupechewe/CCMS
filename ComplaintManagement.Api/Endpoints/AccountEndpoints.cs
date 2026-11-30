using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Models;
using ComplaintManagement.Api.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Endpoints;

internal static class AccountEndpoints
{
    internal static void MapAccountEndpoints(this IEndpointRouteBuilder app)
    {
        var account = app.MapGroup("/api/me").RequireAuthorization().WithTags("Account");
        account.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "private, no-store";
            return await next(context);
        });

        account.MapGet("", async (HttpContext http, ComplaintDbContext db, CancellationToken ct) =>
        {
            var user = AccountSession.GetUser(http);
            return Results.Ok(new
            {
                user.Id, user.FullName, user.Email, user.EmailConfirmed, user.IsActive,
                memberships = await ReadMembershipsAsync(user.Id, db, ct)
            });
        });

        account.MapPatch("/profile", async (UpdateProfile request, HttpContext http, UserManager<User> users) =>
        {
            var name = request.FullName?.Trim();
            if (string.IsNullOrEmpty(name) || name.Length > 200)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["fullName"] = ["Enter a name containing 1–200 characters."]
                });

            var user = AccountSession.GetUser(http);
            user.FullName = name;
            var result = await users.UpdateAsync(user);
            return result.Succeeded ? Results.Ok(new { user.Id, user.FullName, user.Email }) : IdentityFailure(result);
        });

        account.MapPost("/password", async (ChangePassword request, HttpContext http, UserManager<User> users) =>
        {
            if (string.IsNullOrEmpty(request.CurrentPassword) || string.IsNullOrEmpty(request.NewPassword) ||
                request.CurrentPassword.Length > 256 || request.NewPassword.Length > 256)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["password"] = ["Current and new passwords are required and can contain at most 256 characters."]
                });

            var result = await users.ChangePasswordAsync(AccountSession.GetUser(http), request.CurrentPassword, request.NewPassword);
            return result.Succeeded ? Results.NoContent() : IdentityFailure(result);
        }).RequireRateLimiting("auth");

        account.MapPost("/sessions/revoke", async (HttpContext http, UserManager<User> users) =>
        {
            var result = await users.UpdateSecurityStampAsync(AccountSession.GetUser(http));
            return result.Succeeded ? Results.NoContent() : IdentityFailure(result);
        });
    }

    internal static async Task<Membership[]> ReadMembershipsAsync(int userId, ComplaintDbContext db, CancellationToken ct)
    {
        var rows = await db.OrganizationMemberships.AsNoTracking()
            .Where(m => m.UserId == userId && m.IsActive && m.Organization.IsActive)
            .OrderBy(m => m.Organization.Name).ThenBy(m => m.OrganizationId)
            .Select(m => new
            {
                m.Organization.Id, m.Organization.Name, m.Organization.Slug,
                m.Organization.AllowRegisteredSubmissions, m.Organization.SetupCompletedAt, m.Role, m.JoinedAt
            })
            .ToListAsync(ct);

        return rows.Select(m => new Membership(
            m.Id, m.Name, m.Slug, m.AllowRegisteredSubmissions, m.SetupCompletedAt, m.Role, m.JoinedAt,
            Enum.GetValues<OrganizationPermission>()
                .Where(permission => OrganizationRolePermissions.HasPermission(m.Role, permission))
                .Select(permission => permission.ToString()).ToArray())).ToArray();
    }

    private static IResult IdentityFailure(IdentityResult result) =>
        result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure))
            ? Results.Conflict()
            : Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["account"] = result.Errors.Select(e => e.Description).ToArray()
            });

    internal sealed record Membership(int Id, string Name, string Slug, bool AllowRegisteredSubmissions,
        DateTimeOffset? SetupCompletedAt, string Role, DateTime JoinedAt, string[] Permissions);

    private sealed record UpdateProfile(string? FullName);
    private sealed record ChangePassword(string? CurrentPassword, string? NewPassword);
}

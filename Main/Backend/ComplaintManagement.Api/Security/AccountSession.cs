using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services.Accounts;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;

namespace ComplaintManagement.Api.Security;

internal static class AccountSession
{
    internal const string VersionClaim = "session_version";

    /// <summary>The family of refresh tokens the access token was issued with.</summary>
    internal const string FamilyClaim = "sid";

    internal static string GetVersion(string securityStamp) => SessionVersion.From(securityStamp);

    internal static async Task ValidateAsync(TokenValidatedContext context)
    {
        var principal = context.Principal!;
        var userManager = context.HttpContext.RequestServices.GetRequiredService<UserManager<User>>();
        var subject = principal.FindFirstValue(JwtRegisteredClaimNames.Sub);
        var user = int.TryParse(subject, out var userId) ? await userManager.FindByIdAsync(userId.ToString()) : null;
        if (user is not { IsActive: true, EmailConfirmed: true, SecurityStamp: { } stamp } ||
            !string.Equals(principal.FindFirstValue(VersionClaim), GetVersion(stamp), StringComparison.Ordinal))
        {
            context.Fail("The account session is invalid.");
            return;
        }

        // A session ended because its refresh token was copied also loses its access token.
        if (principal.FindFirstValue(FamilyClaim) is { } family &&
            (!Guid.TryParse(family, out var familyId) || await context.HttpContext.RequestServices
                .GetRequiredService<IAccountSessions>().IsRevokedAsync(familyId, context.HttpContext.RequestAborted)))
        {
            context.Fail("The account session is invalid.");
            return;
        }

        var identity = (ClaimsIdentity)principal.Identity!;
        foreach (var claim in identity.FindAll(PlatformAccess.Claim).ToList()) identity.RemoveClaim(claim);
        // The role is read on every request, so removing an administrator takes effect at once.
        if (user.IsPlatformAccount && await PlatformRoles.IsAdminAsync(
                context.HttpContext.RequestServices.GetRequiredService<IApplicationDbContext>(),
                user.Id, context.HttpContext.RequestAborted))
            identity.AddClaim(new Claim(PlatformAccess.Claim, "true"));

        context.HttpContext.Items[typeof(AccountSession)] = user;
    }

    internal static User GetUser(HttpContext http) => (User)http.Items[typeof(AccountSession)]!;

    internal static User? FindUser(HttpContext http) => http.Items[typeof(AccountSession)] as User;
}

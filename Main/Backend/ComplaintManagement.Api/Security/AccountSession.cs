using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;

namespace ComplaintManagement.Api.Security;

internal static class AccountSession
{
    internal const string VersionClaim = "session_version";

    internal static string GetVersion(string securityStamp) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(securityStamp)));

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

        context.HttpContext.Items[typeof(AccountSession)] = user;
    }

    internal static User GetUser(HttpContext http) => (User)http.Items[typeof(AccountSession)]!;
}

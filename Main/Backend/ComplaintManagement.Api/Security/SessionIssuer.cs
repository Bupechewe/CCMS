using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services.Accounts;
using ComplaintManagement.Application.Services.Legal;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace ComplaintManagement.Api.Security;

/// <summary>The answer to a sign-in or a refresh: a short access token, and the refresh token as a cookie.</summary>
internal static class SessionIssuer
{
    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromMinutes(30);

    public static async Task<IResult> RespondAsync(HttpContext http, IssuedRefreshToken session)
    {
        var services = http.RequestServices;
        var configuration = services.GetRequiredService<IConfiguration>();
        var user = session.User;
        var now = DateTime.UtcNow;
        var expires = now.Add(AccessTokenLifetime);
        var db = services.GetRequiredService<IApplicationDbContext>();
        // The first token of the family was issued at sign-in; renewing does not move it.
        var signedInAt = await db.RefreshTokens.Where(t => t.FamilyId == session.FamilyId)
            .MinAsync(t => t.CreatedAt, http.RequestAborted);
        var token = new JwtSecurityToken(
            issuer: configuration["Jwt:Issuer"],
            audience: configuration["Jwt:Audience"],
            claims:
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email!),
                new Claim(JwtRegisteredClaimNames.Name, user.FullName),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
                new Claim(AccountSession.VersionClaim, SessionVersion.From(user.SecurityStamp!)),
                new Claim(AccountSession.FamilyClaim, session.FamilyId.ToString("N")),
                TermsRequirement.ToClaim(signedInAt)
            ],
            notBefore: now,
            expires: expires,
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Convert.FromBase64String(configuration["Jwt:SigningKey"]!)),
                SecurityAlgorithms.HmacSha256));

        var isPlatformAdmin = await PlatformRoles.IsAdminAsync(db, user.Id, http.RequestAborted);
        var pendingTerms = await services.GetRequiredService<ITermsService>()
            .PendingAsync(user.Id, signedInAt, http.RequestAborted);
        SessionCookie.Set(http, session.Token, session.ExpiresAt);
        return Results.Ok(new
        {
            accessToken = new JwtSecurityTokenHandler().WriteToken(token),
            tokenType = "Bearer",
            expiresAt = expires,
            user = new
            {
                user.Id, user.FullName, user.Email, isPlatformAdmin, user.MustChangePassword,
                termsAcceptanceRequired = pendingTerms.Length > 0
            }
        });
    }
}

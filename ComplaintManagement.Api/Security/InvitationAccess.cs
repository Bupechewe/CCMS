using System.Security.Cryptography;
using System.Text;
using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Models;
using Microsoft.AspNetCore.WebUtilities;

namespace ComplaintManagement.Api.Security;

internal static class InvitationAccess
{
    internal static IQueryable<OrganizationInvitation> Pending(ComplaintDbContext db, string? token, DateTime now)
    {
        if (token is not { Length: 43 })
            return db.OrganizationInvitations.Where(_ => false);

        try
        {
            var bytes = WebEncoders.Base64UrlDecode(token);
            if (bytes.Length != 32 || WebEncoders.Base64UrlEncode(bytes) != token)
                return db.OrganizationInvitations.Where(_ => false);
        }
        catch (FormatException)
        {
            return db.OrganizationInvitations.Where(_ => false);
        }

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
        return db.OrganizationInvitations.Where(i => i.TokenHash == hash && i.AcceptedAt == null &&
            i.RevokedAt == null && i.ExpiresAt > now && i.Organization.IsActive);
    }

    internal static bool TryGetRole(string? value, out string role) =>
        OrganizationRole.TryNormalize(value, out role) && role is not (OrganizationRole.Owner or OrganizationRole.LegacyMember);
}

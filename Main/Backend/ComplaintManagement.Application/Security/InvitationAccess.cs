using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using System.Security.Cryptography;
using System.Text;
using System.Buffers.Text;

namespace ComplaintManagement.Application.Security;

public static class InvitationAccess
{
    public static IQueryable<OrganizationInvitation> Pending(IApplicationDbContext db, string? token, DateTime now)
    {
        if (token is not { Length: 43 })
            return db.OrganizationInvitations.Where(_ => false);

        try
        {
            var bytes = Base64Url.DecodeFromChars(token);
            if (bytes.Length != 32 || Base64Url.EncodeToString(bytes) != token)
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

    public static bool TryGetRole(string? value, out string role) =>
        OrganizationRole.TryNormalize(value, out role) && role is not (OrganizationRole.Owner or OrganizationRole.LegacyMember);
}

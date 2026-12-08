using System.Security.Claims;
using System.Security.Cryptography;
using ComplaintManagement.Domain.Entities;

namespace ComplaintManagement.Application.Common;

/// <summary>Small helpers shared by the services.</summary>
public static class ServiceHelpers
{
    public static bool TryGetUserId(ClaimsPrincipal principal, out int userId) =>
        int.TryParse(principal.FindFirstValue("sub"), out userId);

    public static string GenerateComplaintReference() =>
        "CMP-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public static bool AllowsSubmission(Organization organization, string mode) => mode switch
    {
        "registered" => organization.AllowRegisteredSubmissions,
        "guest" => organization.AllowGuestSubmissions,
        "anonymous" => organization.AllowAnonymousSubmissions,
        _ => false
    };
}

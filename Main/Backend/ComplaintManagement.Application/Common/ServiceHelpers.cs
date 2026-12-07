using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using ComplaintManagement.Domain.Entities;

namespace ComplaintManagement.Application.Common;

/// <summary>Small helpers shared by the services.</summary>
public static class ServiceHelpers
{
    public static bool TryGetUserId(ClaimsPrincipal principal, out int userId) =>
        int.TryParse(principal.FindFirstValue("sub"), out userId);

    public static Dictionary<string, string[]> Validate<T>(T request) where T : class
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(request, new ValidationContext(request), results, validateAllProperties: true);
        return results
            .SelectMany(r => r.MemberNames.DefaultIfEmpty(string.Empty).Select(member =>
                (member, message: r.ErrorMessage ?? "Invalid value.")))
            .GroupBy(x => x.member)
            .ToDictionary(g => g.Key, g => g.Select(x => x.message).ToArray());
    }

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

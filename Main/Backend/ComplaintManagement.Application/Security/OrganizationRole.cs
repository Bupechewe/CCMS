
namespace ComplaintManagement.Application.Security;

/// <summary>
/// Canonical organization-level roles. Platform administrators are deliberately
/// not represented here because platform access is not an organization membership.
/// </summary>
public static class OrganizationRole
{
    public const string Owner = "Owner";
    public const string Administrator = "OrganizationAdministrator";
    public const string ComplaintHandler = "ComplaintHandler";
    public const string Complainant = "Complainant";

    // Compatibility roles retained while existing membership data is migrated.
    public const string LegacyMember = "Member";
    public const string LegacyAdmin = "Admin";
    public const string LegacyManager = "Manager";
    public const string LegacyAgent = "Agent";

    public static bool TryNormalize(string? value, out string canonicalRole)
    {
        canonicalRole = value?.Trim().ToUpperInvariant() switch
        {
            "OWNER" => Owner,
            "ORGANIZATIONADMINISTRATOR" or "ORGANIZATION ADMINISTRATOR" or "ADMIN" => Administrator,
            "COMPLAINTHANDLER" or "COMPLAINT HANDLER" or "MANAGER" or "AGENT" => ComplaintHandler,
            "COMPLAINANT" => Complainant,
            "MEMBER" => LegacyMember,
            _ => string.Empty
        };

        return canonicalRole.Length > 0;
    }
}

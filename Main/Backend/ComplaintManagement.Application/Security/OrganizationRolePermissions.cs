
namespace ComplaintManagement.Application.Security;

/// <summary>
/// Central organization-role permission matrix. Resource-level authorization
/// (for example, whether a handler is assigned to a particular complaint)
/// must still be checked separately by the relevant application service.
/// </summary>
public static class OrganizationRolePermissions
{
    private static readonly HashSet<OrganizationPermission> AdministratorPermissions =
    [
        OrganizationPermission.ViewOrganization,
        OrganizationPermission.ManageOrganization,
        OrganizationPermission.ManageMemberships,
        OrganizationPermission.ConfigureWorkflows,
        OrganizationPermission.ViewOrganizationComplaints,
        OrganizationPermission.SubmitComplaints,
        OrganizationPermission.TransitionComplaints,
        OrganizationPermission.ManageAssignments,
        OrganizationPermission.ManageComplaintPriority,
        OrganizationPermission.CommunicateOnAssignedComplaints,
        OrganizationPermission.CommunicateOnOwnComplaints,
        OrganizationPermission.ViewReports,
        OrganizationPermission.ManageCategories,
        OrganizationPermission.ManageSlaPolicies,
        OrganizationPermission.ViewAuditLog,
        OrganizationPermission.ManageIntegrations
    ];

    public static bool HasPermission(string? role, OrganizationPermission permission)
    {
        if (!OrganizationRole.TryNormalize(role, out var normalizedRole))
            return false;

        if (normalizedRole is OrganizationRole.Owner or OrganizationRole.Administrator)
            return AdministratorPermissions.Contains(permission);

        return normalizedRole switch
        {
            OrganizationRole.ComplaintHandler => permission is
                OrganizationPermission.ViewAssignedComplaints or
                OrganizationPermission.TransitionComplaints or
                OrganizationPermission.ManageComplaintPriority or
                OrganizationPermission.CommunicateOnAssignedComplaints,

            OrganizationRole.Complainant => permission is
                OrganizationPermission.SubmitComplaints or
                OrganizationPermission.TrackOwnComplaints or
                OrganizationPermission.CommunicateOnOwnComplaints,

            // Existing "Member" memberships are kept read-only until migrated.
            OrganizationRole.LegacyMember => permission is
                OrganizationPermission.ViewOrganization or
                OrganizationPermission.ViewOrganizationComplaints,

            _ => false
        };
    }

    public static bool CanManageRole(string? actorRole, string? targetRole)
    {
        if (!HasPermission(actorRole, OrganizationPermission.ManageMemberships))
            return false;

        // Ownership is a separate transfer operation, never an ordinary role assignment.
        if (!OrganizationRole.TryNormalize(actorRole, out var normalizedActor) ||
            !OrganizationRole.TryNormalize(targetRole, out var normalizedTarget) ||
            normalizedTarget == OrganizationRole.Owner)
            return false;

        // Only the current Owner may delegate the Administrator privilege.
        if (normalizedTarget == OrganizationRole.Administrator)
            return normalizedActor == OrganizationRole.Owner;

        return HasPermission(normalizedActor, OrganizationPermission.ManageMemberships);
    }
}

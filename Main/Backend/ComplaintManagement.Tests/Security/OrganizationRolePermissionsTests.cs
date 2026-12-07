using ComplaintManagement.Application.Security;
using Xunit;

namespace ComplaintManagement.Tests.Security;

public sealed class OrganizationRolePermissionsTests
{
    [Theory]
    [InlineData("Owner")]
    [InlineData("OrganizationAdministrator")]
    [InlineData("Admin")]
    public void OrganizationAdministrators_CanManageMemberships(string role)
    {
        Assert.True(OrganizationRolePermissions.HasPermission(
            role, OrganizationPermission.ManageMemberships));
    }

    [Theory]
    [InlineData("ComplaintHandler")]
    [InlineData("Manager")]
    [InlineData("Agent")]
    public void ComplaintHandlers_CanTransitionButCannotManageMemberships(string role)
    {
        Assert.True(OrganizationRolePermissions.HasPermission(
            role, OrganizationPermission.TransitionComplaints));
        Assert.False(OrganizationRolePermissions.HasPermission(
            role, OrganizationPermission.ManageMemberships));
        Assert.False(OrganizationRolePermissions.HasPermission(
            role, OrganizationPermission.ViewAuditLog));
    }

    [Fact]
    public void OwnersAdministratorsAndAssignedHandlers_CanManageComplaintPriority()
    {
        Assert.True(OrganizationRolePermissions.HasPermission("Owner", OrganizationPermission.ManageComplaintPriority));
        Assert.True(OrganizationRolePermissions.HasPermission("OrganizationAdministrator", OrganizationPermission.ManageComplaintPriority));
        Assert.True(OrganizationRolePermissions.HasPermission("ComplaintHandler", OrganizationPermission.ManageComplaintPriority));
        Assert.False(OrganizationRolePermissions.HasPermission("Complainant", OrganizationPermission.ManageComplaintPriority));
        Assert.False(OrganizationRolePermissions.HasPermission("Member", OrganizationPermission.ManageComplaintPriority));
    }

    [Fact]
    public void Complainant_CanTrackOwnComplaintsButCannotViewOrganizationComplaints()
    {
        Assert.True(OrganizationRolePermissions.HasPermission(
            OrganizationRole.Complainant, OrganizationPermission.TrackOwnComplaints));
        Assert.False(OrganizationRolePermissions.HasPermission(
            OrganizationRole.Complainant, OrganizationPermission.ViewOrganizationComplaints));
        Assert.False(OrganizationRolePermissions.HasPermission(
            OrganizationRole.Complainant, OrganizationPermission.TransitionComplaints));
    }

    [Fact]
    public void LegacyMember_IsReadOnlyAndCannotEscalatePrivileges()
    {
        Assert.True(OrganizationRolePermissions.HasPermission(
            OrganizationRole.LegacyMember, OrganizationPermission.ViewOrganizationComplaints));
        Assert.False(OrganizationRolePermissions.HasPermission(
            OrganizationRole.LegacyMember, OrganizationPermission.TransitionComplaints));
        Assert.False(OrganizationRolePermissions.HasPermission(
            OrganizationRole.LegacyMember, OrganizationPermission.ManageMemberships));
    }


    [Fact]
    public void OnlyOwner_CanGrantAdministratorRole()
    {
        Assert.True(OrganizationRolePermissions.CanManageRole(
            OrganizationRole.Owner, OrganizationRole.Administrator));
        Assert.False(OrganizationRolePermissions.CanManageRole(
            OrganizationRole.Administrator, OrganizationRole.Administrator));
        Assert.False(OrganizationRolePermissions.CanManageRole(
            OrganizationRole.ComplaintHandler, OrganizationRole.Administrator));
    }

    [Fact]
    public void Administrator_CanManageOperationalMembershipRoles()
    {
        Assert.True(OrganizationRolePermissions.CanManageRole(
            OrganizationRole.Administrator, OrganizationRole.ComplaintHandler));
        Assert.True(OrganizationRolePermissions.CanManageRole(
            OrganizationRole.Administrator, OrganizationRole.Complainant));
        Assert.False(OrganizationRolePermissions.CanManageRole(
            OrganizationRole.Administrator, OrganizationRole.Owner));
    }

    [Fact]
    public void UnknownRoles_AreDeniedByDefault()
    {
        Assert.False(OrganizationRolePermissions.HasPermission(
            "SuperUser", OrganizationPermission.ManageOrganization));
        Assert.False(OrganizationRolePermissions.HasPermission(
            null, OrganizationPermission.ViewOrganization));
    }

    [Fact]
    public void OrdinaryMembershipManagement_CannotGrantOwnership()
    {
        Assert.False(OrganizationRolePermissions.CanManageRole(
            OrganizationRole.Owner, OrganizationRole.Owner));
        Assert.True(OrganizationRolePermissions.CanManageRole(
            OrganizationRole.Owner, OrganizationRole.ComplaintHandler));
        Assert.False(OrganizationRolePermissions.CanManageRole(
            OrganizationRole.ComplaintHandler, OrganizationRole.Complainant));
    }
}

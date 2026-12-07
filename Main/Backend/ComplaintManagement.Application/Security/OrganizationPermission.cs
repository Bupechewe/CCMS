
namespace ComplaintManagement.Application.Security;

public enum OrganizationPermission
{
    ViewOrganization,
    ManageOrganization,
    ManageMemberships,
    ConfigureWorkflows,
    ViewOrganizationComplaints,
    ViewAssignedComplaints,
    SubmitComplaints,
    TrackOwnComplaints,
    TransitionComplaints,
    ManageAssignments,
    ManageComplaintPriority,
    CommunicateOnAssignedComplaints,
    CommunicateOnOwnComplaints,
    ViewReports,
    ManageCategories,
    ManageSlaPolicies,
    ViewAuditLog,
    ManageIntegrations
}

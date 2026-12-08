using ComplaintManagement.Application.Services.Accounts;
using ComplaintManagement.Application.Services.Idempotency;
using ComplaintManagement.Application.Services.Activity;
using ComplaintManagement.Application.Services.Attachments;
using ComplaintManagement.Application.Services.Communication;
using ComplaintManagement.Application.Services.Complaints;
using ComplaintManagement.Application.Services.Intake;
using ComplaintManagement.Application.Services.Memberships;
using ComplaintManagement.Application.Services.Notifications;
using ComplaintManagement.Application.Services.OrganizationConfiguration;
using ComplaintManagement.Application.Services.Reporting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ComplaintManagement.Application;

public static class DependencyInjection
{
    /// <summary>Registers the application services the controllers call.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IComplaintActivityService, ComplaintActivityService>();
        services.AddScoped<IComplaintCommunicationService, ComplaintCommunicationService>();
        services.AddScoped<IPublicComplaintTimelineService, PublicComplaintTimelineService>();
        services.AddScoped<IComplaintCategoryService, ComplaintCategoryService>();
        services.AddScoped<IComplaintClassificationService, ComplaintClassificationService>();
        services.AddScoped<IComplaintService, ComplaintService>();
        services.AddScoped<IComplaintSlaManagementService, ComplaintSlaManagementService>();
        services.AddScoped<IComplaintWorkspaceService, ComplaintWorkspaceService>();
        services.AddScoped<IWorkflowPublicationService, WorkflowPublicationService>();
        services.AddScoped<IWorkflowService, WorkflowService>();
        services.AddScoped<IComplaintIntakeService, ComplaintIntakeService>();
        services.AddScoped<IInvitationService, InvitationService>();
        services.AddScoped<IMembershipService, MembershipService>();
        services.AddScoped<IInAppNotificationService, InAppNotificationService>();
        services.AddScoped<IAccountNotificationService, AccountNotificationService>();
        services.AddScoped<INotificationPreferenceService, NotificationPreferenceService>();
        services.AddScoped<IOrganizationAuditService, OrganizationAuditService>();
        services.AddScoped<IOrganizationDepartmentService, OrganizationDepartmentService>();
        services.AddScoped<IOrganizationProfileService, OrganizationProfileService>();
        services.AddScoped<IOrganizationService, OrganizationService>();
        services.AddScoped<IOrganizationSetupService, OrganizationSetupService>();
        services.AddScoped<IOrganizationSlaPolicyService, OrganizationSlaPolicyService>();
        services.AddScoped<IPublicComplaintConfigurationService, PublicComplaintConfigurationService>();
        services.AddScoped<IOrganizationReportingService, OrganizationReportingService>();
        services.AddScoped<IAttachmentService, AttachmentService>();
        services.AddScoped<IIdempotencyService, IdempotencyService>();
        services.AddScoped<IAccountAudit, AccountAudit>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<Security.SecretHasher>();
        services.AddScoped<IAccountSessions, AccountSessions>();
        services.AddScoped<IAccountDeletionService, AccountDeletionService>();
        services.AddScoped<Services.Reporting.IReportExportService, Services.Reporting.ReportExportService>();
        services.AddSingleton<Services.Reporting.IReportWriter, Services.Reporting.CsvReportWriter>();
        services.AddScoped<Services.Checklists.IChecklistService, Services.Checklists.ChecklistService>();
        services.AddScoped<IAccountCodeService, AccountCodeService>();
        services.AddScoped<ISignInGuard, SignInGuard>();
        services.AddScoped<IPasswordResetService, PasswordResetService>();
        services.AddScoped<Services.Platform.PlatformAdminBootstrapper>();
        services.AddScoped<IBackupCodeService, BackupCodeService>();
        services.AddScoped<IAccountRecoveryService, AccountRecoveryService>();
        services.AddSingleton<Common.JobMonitor>();
        services.AddScoped<Services.Legal.ILegalService, Services.Legal.LegalService>();
        services.AddScoped<Services.Legal.ITermsService, Services.Legal.TermsService>();
        services.AddScoped<Services.Platform.IPlatformQueryService, Services.Platform.PlatformQueryService>();
        services.AddScoped<Services.Platform.IPlatformActionService, Services.Platform.PlatformActionService>();
        return services;
    }
}

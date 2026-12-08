using ComplaintManagement.Domain.Entities;

using Microsoft.AspNetCore.Identity;

using Microsoft.EntityFrameworkCore;

using Microsoft.EntityFrameworkCore.ChangeTracking;

using Microsoft.EntityFrameworkCore.Infrastructure;



namespace ComplaintManagement.Application.Interfaces;



/// <summary>The data the application layer reads and writes. Implemented by the infrastructure DbContext.</summary>

public interface IApplicationDbContext

{

    DbSet<User> Users { get; }

    DbSet<Organization> Organizations { get; }

    DbSet<ComplaintCategory> ComplaintCategories { get; }

    DbSet<OrganizationDepartment> OrganizationDepartments { get; }

    DbSet<OrganizationMembership> OrganizationMemberships { get; }

    DbSet<OrganizationInvitation> OrganizationInvitations { get; }

    DbSet<OrganizationAuditEvent> OrganizationAuditEvents { get; }

    DbSet<WorkflowState> WorkflowStates { get; }

    DbSet<WorkflowDefinition> WorkflowDefinitions { get; }

    DbSet<WorkflowTransition> WorkflowTransitions { get; }

    DbSet<Complaint> Complaints { get; }

    DbSet<OrganizationSlaPolicy> OrganizationSlaPolicies { get; }

    DbSet<ComplaintSla> ComplaintSlas { get; }

    DbSet<ComplaintSlaEscalation> ComplaintSlaEscalations { get; }

    DbSet<InAppNotification> InAppNotifications { get; }

    DbSet<UserNotificationPreference> UserNotificationPreferences { get; }

    DbSet<NotificationOutboxMessage> NotificationOutboxMessages { get; }

    DbSet<ComplaintGuestAccess> ComplaintGuestAccesses { get; }

    DbSet<ComplaintAssignmentHistory> ComplaintAssignmentHistory { get; }

    DbSet<ComplaintLifecycleHistory> ComplaintLifecycleHistory { get; }

    DbSet<ComplaintPriorityHistory> ComplaintPriorityHistory { get; }

    DbSet<OrganizationPriorityOption> OrganizationPriorityOptions { get; }

    DbSet<ComplaintMessage> ComplaintMessages { get; }

    DbSet<ComplaintAttachment> ComplaintAttachments { get; }

    DbSet<ComplaintClassificationHistory> ComplaintClassificationHistory { get; }



    DbSet<IdempotencyRecord> IdempotencyRecords { get; }
    DbSet<AccountAuditEvent> AccountAuditEvents { get; }
    DbSet<AccountCode> AccountCodes { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<BackupCode> BackupCodes { get; }
    DbSet<LegalDocument> LegalDocuments { get; }
    DbSet<TermsAcceptance> TermsAcceptances { get; }
    DbSet<ChecklistProgress> ChecklistProgress { get; }
    DbSet<IdentityUserClaim<int>> UserClaims { get; }
    DbSet<IdentityUserLogin<int>> UserLogins { get; }
    DbSet<IdentityUserToken<int>> UserTokens { get; }
    DbSet<IdentityRole<int>> Roles { get; }
    DbSet<IdentityUserRole<int>> UserRoles { get; }

    DatabaseFacade Database { get; }

    ChangeTracker ChangeTracker { get; }

    EntityEntry<TEntity> Entry<TEntity>(TEntity entity) where TEntity : class;



    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

}


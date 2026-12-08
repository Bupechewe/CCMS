using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
namespace ComplaintManagement.Infrastructure.Data;

public class ComplaintDbContext
    : IdentityDbContext<User, IdentityRole<int>, int>, IApplicationDbContext, IDataProtectionKeyContext
{
    private readonly LiveSignalInterceptor? _liveSignals;

    public ComplaintDbContext(
        DbContextOptions<ComplaintDbContext> options,
        ILiveSignals? liveSignals = null)
        : base(options)
    {
        if (liveSignals is not null) _liveSignals = new LiveSignalInterceptor(liveSignals);
    }

    // Added here rather than at registration, so that every way of configuring the context keeps it.
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        if (_liveSignals is not null) optionsBuilder.AddInterceptors(_liveSignals);
    }

    public DbSet<Organization> Organizations => Set<Organization>();

    // Used only when DataProtection:KeyStore is "Database".
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
    public DbSet<ComplaintCategory> ComplaintCategories
        => Set<ComplaintCategory>();

    public DbSet<OrganizationDepartment> OrganizationDepartments
        => Set<OrganizationDepartment>();
    public DbSet<OrganizationMembership> OrganizationMemberships
        => Set<OrganizationMembership>();
    public DbSet<OrganizationInvitation> OrganizationInvitations
        => Set<OrganizationInvitation>();
    public DbSet<OrganizationAuditEvent> OrganizationAuditEvents
        => Set<OrganizationAuditEvent>();
    public DbSet<WorkflowState> WorkflowStates
    => Set<WorkflowState>();
    public DbSet<WorkflowDefinition> WorkflowDefinitions
    => Set<WorkflowDefinition>();

    public DbSet<WorkflowTransition> WorkflowTransitions
    => Set<WorkflowTransition>();

    public DbSet<Complaint> Complaints => Set<Complaint>();

    public DbSet<OrganizationSlaPolicy> OrganizationSlaPolicies
        => Set<OrganizationSlaPolicy>();

    public DbSet<ComplaintSla> ComplaintSlas
        => Set<ComplaintSla>();

    public DbSet<ComplaintSlaEscalation> ComplaintSlaEscalations
        => Set<ComplaintSlaEscalation>();


    public DbSet<InAppNotification> InAppNotifications => Set<InAppNotification>();
    public DbSet<UserNotificationPreference> UserNotificationPreferences => Set<UserNotificationPreference>();

    public DbSet<NotificationOutboxMessage> NotificationOutboxMessages
        => Set<NotificationOutboxMessage>();

    public DbSet<ComplaintGuestAccess> ComplaintGuestAccesses => Set<ComplaintGuestAccess>();
    public DbSet<ComplaintAssignmentHistory> ComplaintAssignmentHistory => Set<ComplaintAssignmentHistory>();
    public DbSet<ComplaintLifecycleHistory> ComplaintLifecycleHistory => Set<ComplaintLifecycleHistory>();
    public DbSet<ComplaintPriorityHistory> ComplaintPriorityHistory => Set<ComplaintPriorityHistory>();
    public DbSet<OrganizationPriorityOption> OrganizationPriorityOptions => Set<OrganizationPriorityOption>();
    public DbSet<ComplaintMessage> ComplaintMessages => Set<ComplaintMessage>();
    public DbSet<ComplaintAttachment> ComplaintAttachments => Set<ComplaintAttachment>();

    public DbSet<ComplaintClassificationHistory> ComplaintClassificationHistory
        => Set<ComplaintClassificationHistory>();


    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    public DbSet<AccountAuditEvent> AccountAuditEvents => Set<AccountAuditEvent>();

    public DbSet<AccountCode> AccountCodes => Set<AccountCode>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<BackupCode> BackupCodes => Set<BackupCode>();
    public DbSet<LegalDocument> LegalDocuments => Set<LegalDocument>();
    public DbSet<TermsAcceptance> TermsAcceptances => Set<TermsAcceptance>();
    public DbSet<ChecklistProgress> ChecklistProgress => Set<ChecklistProgress>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<IdempotencyRecord>(entity =>
        {
            entity.Property(r => r.Scope).HasMaxLength(100).IsRequired();
            entity.Property(r => r.KeyHash).HasMaxLength(64).IsRequired();
            entity.Property(r => r.RequestHash).HasMaxLength(64).IsRequired();
            entity.Property(r => r.Location).HasMaxLength(500);
            entity.Property(r => r.ProtectedResponse).IsRequired();
            // The database, not the code, guarantees that a key completes only once.
            entity.HasIndex(r => new { r.Scope, r.KeyHash }).IsUnique();
            entity.HasIndex(r => r.ExpiresAt);
        });

        modelBuilder.Entity<AccountAuditEvent>(entity =>
        {
            entity.Property(a => a.EventType).HasMaxLength(50).IsRequired();
            entity.Property(a => a.IpAddress).HasMaxLength(45);
            entity.Property(a => a.CorrelationId).HasMaxLength(64);
            entity.HasIndex(a => new { a.UserId, a.OccurredAt });
            entity.HasIndex(a => a.OccurredAt);
            entity.HasOne<User>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(a => a.Reason).HasMaxLength(500);
            entity.Property(a => a.Details).HasMaxLength(200);
            entity.HasIndex(a => new { a.OrganizationId, a.OccurredAt });
            entity.HasOne<User>().WithMany().HasForeignKey(a => a.ActorUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Organization>().WithMany().HasForeignKey(a => a.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AccountCode>(entity =>
        {
            entity.Property(c => c.Purpose).HasMaxLength(30).IsRequired();
            entity.Property(c => c.CodeHash).HasMaxLength(64).IsRequired();
            // The database allows one outstanding code per account and purpose.
            entity.HasIndex(c => new { c.UserId, c.Purpose }).IsUnique();
            entity.HasIndex(c => c.ExpiresAt);
            entity.HasOne<User>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.Property(t => t.TokenHash).HasMaxLength(64).IsRequired();
            entity.Property(t => t.SessionVersion).HasMaxLength(64).IsRequired();
            entity.HasIndex(t => t.TokenHash).IsUnique();
            entity.HasIndex(t => t.FamilyId);
            entity.HasIndex(t => t.UserId);
            entity.HasIndex(t => t.ExpiresAt);
            entity.HasOne<User>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BackupCode>(entity =>
        {
            entity.Property(c => c.CodeHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(c => new { c.UserId, c.CodeHash }).IsUnique();
            entity.HasOne<User>().WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LegalDocument>(entity =>
        {
            entity.Property(d => d.Kind).HasMaxLength(20).IsRequired();
            entity.Property(d => d.Body).IsRequired();
            // The database stops two publications from taking the same version number.
            entity.HasIndex(d => new { d.OrganizationId, d.Kind, d.Version }).IsUnique();
            entity.HasOne<Organization>().WithMany().HasForeignKey(d => d.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(d => d.ConfirmedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TermsAcceptance>(entity =>
        {
            // Unfiltered, so that a platform acceptance (no organization) is also recorded only once.
            entity.HasIndex(a => new { a.UserId, a.OrganizationId, a.Version }).IsUnique().HasFilter(null);
            entity.HasOne<User>().WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Organization>().WithMany().HasForeignKey(a => a.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ChecklistProgress>(entity =>
        {
            entity.Property(p => p.Role).HasMaxLength(30).IsRequired();
            entity.Property(p => p.CompletedSteps).HasMaxLength(500).IsRequired();
            entity.HasIndex(p => new { p.UserId, p.Role }).IsUnique();
            entity.HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        // BE-12: Organization-scoped SLA configuration.
        modelBuilder.Entity<OrganizationSlaPolicy>(entity =>
        {
            entity.HasAlternateKey(p => new { p.Id, p.OrganizationId });

            entity.HasIndex(p => p.OrganizationId).IsUnique();

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(p => p.OrganizationId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.ToTable(t =>
            {
                t.HasCheckConstraint(
                    "CK_SlaPolicy_ResponseTarget",
                    "[ResponseTargetMinutes] > 0");

                t.HasCheckConstraint(
                    "CK_SlaPolicy_ResolutionTarget",
                    "[ResolutionTargetMinutes] > 0");
            });
        });

        modelBuilder.Entity<ComplaintSla>(entity =>
        {
            entity.HasAlternateKey(s => new
            {
                s.Id,
                s.OrganizationId,
                s.ComplaintId
            });

            entity.HasIndex(s => new
            {
                s.ComplaintId,
                s.CycleNumber
            }).IsUnique();

            entity.HasIndex(s => new
            {
                s.OrganizationId,
                s.ResponseDueAt
            });

            entity.HasIndex(s => new
            {
                s.OrganizationId,
                s.ResolutionDueAt
            });

            entity.HasOne<Complaint>()
                .WithMany()
                .HasForeignKey(s => new
                {
                    s.ComplaintId,
                    s.OrganizationId
                })
                .HasPrincipalKey(c => new
                {
                    c.Id,
                    c.OrganizationId
                })
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne<OrganizationSlaPolicy>()
                .WithMany()
                .HasForeignKey(s => new
                {
                    s.PolicyId,
                    s.OrganizationId
                })
                .HasPrincipalKey(p => new
                {
                    p.Id,
                    p.OrganizationId
                })
                .OnDelete(DeleteBehavior.NoAction);

            entity.ToTable(t =>
            {
                t.HasCheckConstraint(
                    "CK_ComplaintSla_Cycle",
                    "[CycleNumber] > 0");

                t.HasCheckConstraint(
                    "CK_ComplaintSla_Targets",
                    "[ResponseTargetMinutes] > 0 AND " +
                    "[ResolutionTargetMinutes] > 0");

                t.HasCheckConstraint(
                    "CK_ComplaintSla_Deadlines",
                    "[ResponseDueAt] > [StartedAt] AND " +
                    "[ResolutionDueAt] > [StartedAt]");
            });
        });

        modelBuilder.Entity<ComplaintSlaEscalation>(entity =>
        {
            entity.Property(e => e.DeadlineType)
                .HasMaxLength(20)
                .IsRequired();

            entity.HasIndex(e => new
            {
                e.ComplaintSlaId,
                e.DeadlineType
            }).IsUnique();

            entity.HasOne<ComplaintSla>()
                .WithMany()
                .HasForeignKey(e => new
                {
                    e.ComplaintSlaId,
                    e.OrganizationId,
                    e.ComplaintId
                })
                .HasPrincipalKey(s => new
                {
                    s.Id,
                    s.OrganizationId,
                    s.ComplaintId
                })
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne<Complaint>()
                .WithMany()
                .HasForeignKey(e => new
                {
                    e.ComplaintId,
                    e.OrganizationId
                })
                .HasPrincipalKey(c => new
                {
                    c.Id,
                    c.OrganizationId
                })
                .OnDelete(DeleteBehavior.NoAction);

            entity.ToTable(t => t.HasCheckConstraint(
                "CK_SlaEscalation_DeadlineType",
                "[DeadlineType] IN ('Response', 'Resolution')"));
        });

        // Workflow transition configuration
modelBuilder.Entity<WorkflowTransition>(entity =>
{
    entity.Property(t => t.Name)
        .HasMaxLength(200)
        .IsRequired();

    entity.HasOne(t => t.WorkflowDefinition)
        .WithMany()
        .HasForeignKey(t => t.WorkflowDefinitionId)
        .OnDelete(DeleteBehavior.Restrict);

    entity.HasOne(t => t.FromState)
        .WithMany()
        .HasForeignKey(t => t.FromStateId)
        .OnDelete(DeleteBehavior.Restrict);

    entity.HasOne(t => t.ToState)
        .WithMany()
        .HasForeignKey(t => t.ToStateId)
        .OnDelete(DeleteBehavior.Restrict);

    entity.HasIndex(t => new
    {
        t.WorkflowDefinitionId,
        t.FromStateId,
        t.ToStateId
    }).IsUnique();
});

     // Workflow state configuration
modelBuilder.Entity<WorkflowState>(entity =>
{
    entity.Property(s => s.Name)
        .HasMaxLength(200)
        .IsRequired();

    entity.Property(s => s.Code)
        .HasMaxLength(100)
        .IsRequired();

    entity.Property(s => s.LifecycleStage).HasMaxLength(20).HasDefaultValue("Active").IsRequired();
    entity.ToTable(t => t.HasCheckConstraint("CK_WorkflowStates_LifecycleStage", "[LifecycleStage] IN ('Active', 'Resolved', 'Closed')"));

    entity.HasOne(s => s.WorkflowDefinition)
        .WithMany()
        .HasForeignKey(s => s.WorkflowDefinitionId)
        .OnDelete(DeleteBehavior.Restrict);

    entity.HasIndex(s => new
    {
        s.WorkflowDefinitionId,
        s.Code
    }).IsUnique();
});

        // Workflow definition configuration
modelBuilder.Entity<WorkflowDefinition>(entity =>
{
    entity.Property(w => w.IsPublished).HasDefaultValue(false);
    entity.Property(w => w.IsIntakeDefault).HasDefaultValue(false);
    entity.HasIndex(w => w.OrganizationId)
        .IsUnique()
        .HasFilter("[IsIntakeDefault] = 1");
    entity.ToTable(t => t.HasCheckConstraint("CK_WorkflowDefinitions_IntakeDefault",
        "[IsIntakeDefault] = 0 OR ([IsPublished] = 1 AND [IsActive] = 1)"));

    entity.Property(w => w.Name)
        .HasMaxLength(200)
        .IsRequired();

    entity.HasOne(w => w.Organization)
        .WithMany()
        .HasForeignKey(w => w.OrganizationId)
        .OnDelete(DeleteBehavior.Restrict);

    entity.HasIndex(w => new
    {
        w.OrganizationId,
        w.Name
    }).IsUnique();
});


        // Each organization owns its complaint category definitions.
        modelBuilder.Entity<ComplaintCategory>(entity =>
        {
            entity.Property(c => c.Name)
                .HasMaxLength(150)
                .IsRequired();

            entity.Property(c => c.Code)
                .HasMaxLength(50)
                .IsRequired();

            entity.Property(c => c.Description)
                .HasMaxLength(1000);

            entity.Property(c => c.IsActive)
                .HasDefaultValue(true);

            entity.HasOne(c => c.Organization)
                .WithMany()
                .HasForeignKey(c => c.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(c => new
            {
                c.OrganizationId,
                c.Code
            }).IsUnique();
        });


        // Departments are defined independently for each organization.
        modelBuilder.Entity<OrganizationDepartment>(entity =>
        {
            entity.Property(d => d.Name)
                .HasMaxLength(150)
                .IsRequired();

            entity.Property(d => d.Code)
                .HasMaxLength(50)
                .IsRequired();

            entity.Property(d => d.Description)
                .HasMaxLength(1000);

            entity.Property(d => d.IsActive)
                .HasDefaultValue(true);

            entity.HasOne(d => d.Organization)
                .WithMany()
                .HasForeignKey(d => d.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(d => new
            {
                d.OrganizationId,
                d.Code
            }).IsUnique();
        });


        // A complaint can reference only category/department records
        // belonging to the same organization.
        //
        // The alternate keys support composite foreign keys containing
        // both the referenced ID and OrganizationId.

        modelBuilder.Entity<ComplaintCategory>()
            .HasAlternateKey(c => new { c.Id, c.OrganizationId });

        modelBuilder.Entity<OrganizationDepartment>()
            .HasAlternateKey(d => new { d.Id, d.OrganizationId });

        modelBuilder.Entity<Complaint>(entity =>
        {
            entity.HasOne(c => c.Category)
                .WithMany()
                .HasForeignKey(c => new
                {
                    c.CategoryId,
                    c.OrganizationId
                })
                .HasPrincipalKey(c => new
                {
                    c.Id,
                    c.OrganizationId
                })
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne(c => c.Department)
                .WithMany()
                .HasForeignKey(c => new
                {
                    c.DepartmentId,
                    c.OrganizationId
                })
                .HasPrincipalKey(d => new
                {
                    d.Id,
                    d.OrganizationId
                })
                .OnDelete(DeleteBehavior.NoAction);
        });


        modelBuilder.Entity<ComplaintClassificationHistory>(entity =>
        {
            entity.HasKey(h => h.Id);

            entity.HasOne(h => h.Complaint)
                .WithMany()
                .HasForeignKey(h => new { h.ComplaintId, h.OrganizationId })
                .HasPrincipalKey(c => new { c.Id, c.OrganizationId })
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasIndex(h => new
            {
                h.ComplaintId,
                h.OccurredAt,
                h.Id
            });
        });

        // Organization configuration
        modelBuilder.Entity<Organization>(entity =>
        {
            entity.Property(o => o.Description).HasMaxLength(1000);
            entity.Property(o => o.Website).HasMaxLength(500);
            entity.Property(o => o.PublicContactEmail).HasMaxLength(320);

            entity.Property(o => o.AllowRegisteredSubmissions)
                .HasDefaultValue(true);

            entity.Property(o => o.AllowGuestSubmissions)
                .HasDefaultValue(false);

            entity.Property(o => o.AllowAnonymousSubmissions).HasDefaultValue(false);
            entity.Property(o => o.AnonymousRetentionDays).HasDefaultValue(365);
            entity.ToTable(t => t.HasCheckConstraint("CK_Organizations_AnonymousRetentionDays",
                "[AnonymousRetentionDays] BETWEEN 1 AND 3650"));

            entity.Property(o => o.Name)
                .HasMaxLength(200)
                .IsRequired();

            entity.Property(o => o.Slug)
                .HasMaxLength(100)
                .IsRequired();

            entity.HasIndex(o => o.Slug)
                .IsUnique();
        });

        // User configuration
        modelBuilder.Entity<User>(entity =>
        {

            entity.ToTable("Users");
            entity.Property(u => u.FullName)
                .HasMaxLength(200)
                .IsRequired();

            entity.Property(u => u.Email)
                .HasMaxLength(320)
                .IsRequired();

            entity.Property(u => u.PasswordHash)
                .HasMaxLength(500)
                .IsRequired();

            entity.HasIndex(u => u.Email)
                .IsUnique();

            // The daily deletion job looks for requests that are waiting.
            entity.HasIndex(u => u.DeletionRequestedAt)
                .HasFilter("[DeletionRequestedAt] IS NOT NULL AND [AnonymizedAt] IS NULL");
        });

        // Organization membership configuration
        modelBuilder.Entity<OrganizationMembership>(entity =>
        {
            entity.Property(m => m.Role)
                .HasMaxLength(50)
                .IsRequired();

            entity.HasIndex(m => new
            {
                m.OrganizationId,
                m.UserId
            }).IsUnique();

            entity.HasOne(m => m.Organization)
                .WithMany()
                .HasForeignKey(m => m.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(m => m.User)
                .WithMany()
                .HasForeignKey(m => m.UserId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OrganizationInvitation>(entity =>
        {
            entity.Property(i => i.Email).HasMaxLength(320).IsRequired();
            entity.Property(i => i.NormalizedEmail).HasMaxLength(320).IsRequired();
            entity.Property(i => i.Role).HasMaxLength(50).IsRequired();
            entity.Property(i => i.TokenHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(i => i.TokenHash).IsUnique();
            entity.HasIndex(i => new { i.OrganizationId, i.NormalizedEmail, i.ExpiresAt });
            entity.HasOne(i => i.Organization).WithMany().HasForeignKey(i => i.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(i => i.InvitedByUser).WithMany().HasForeignKey(i => i.InvitedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(i => i.AcceptedByUserId).OnDelete(DeleteBehavior.Restrict);
        });


        modelBuilder.Entity<InAppNotification>(entity =>
        {
            entity.HasKey(n => n.Id);

            entity.Property(n => n.EventType)
                .HasMaxLength(100)
                .IsRequired();

            entity.Property(n => n.DeduplicationKey)
                .HasMaxLength(200)
                .IsRequired();

            entity.HasIndex(n => n.DeduplicationKey)
                .IsUnique();

            entity.HasIndex(n => new
            {
                n.OrganizationId,
                n.RecipientUserId,
                n.CreatedAt,
                n.Id
            });

            entity.HasOne<Complaint>()
                .WithMany()
                .HasForeignKey(n => new
                {
                    n.ComplaintId,
                    n.OrganizationId
                })
                .HasPrincipalKey(c => new
                {
                    c.Id,
                    c.OrganizationId
                })
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(n => n.RecipientUserId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<UserNotificationPreference>(entity =>
        {
            entity.HasKey(p => p.Id);

            entity.HasIndex(p => new
            {
                p.OrganizationId,
                p.UserId
            })
            // Unfiltered, so that each account also has at most one account-level (null) row.
            .IsUnique()
            .HasFilter(null);

            entity.HasOne<Organization>()
                .WithMany()
                .HasForeignKey(p => p.OrganizationId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(p => p.UserId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<NotificationOutboxMessage>(entity =>
        {
            entity.HasKey(n => n.Id);

            entity.Property(n => n.EventType)
                .HasMaxLength(100)
                .IsRequired();

            entity.Property(n => n.DeduplicationKey)
                .HasMaxLength(200)
                .IsRequired();

            entity.Property(n => n.LastErrorCode)
                .HasMaxLength(100);

            entity.HasIndex(n => n.DeduplicationKey)
                .IsUnique();

            entity.HasIndex(n => new
            {
                n.SentAt,
                n.FailedAt,
                n.NextAttemptAt,
                n.LeaseExpiresAt
            });

            entity.HasIndex(n => new
            {
                n.OrganizationId,
                n.ComplaintId,
                n.CreatedAt
            });

            entity.HasOne<Complaint>()
                .WithMany()
                .HasForeignKey(n => new
                {
                    n.ComplaintId,
                    n.OrganizationId
                })
                .HasPrincipalKey(c => new
                {
                    c.Id,
                    c.OrganizationId
                })
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasOne<User>()
                .WithMany()
                .HasForeignKey(n => n.RecipientUserId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<OrganizationAuditEvent>(entity =>
        {
            entity.Property(a => a.EventType).HasMaxLength(100).IsRequired();
            entity.Property(a => a.TargetEmail).HasMaxLength(320);
            entity.Property(a => a.Details).HasMaxLength(1000);
            entity.HasIndex(a => new { a.OrganizationId, a.OccurredAt });
            entity.HasOne<Organization>().WithMany().HasForeignKey(a => a.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(a => a.ActorUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(a => a.TargetUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ComplaintGuestAccess>(entity =>
        {
            entity.Property(a => a.TokenHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(a => a.TokenHash).IsUnique();
            entity.HasIndex(a => a.ComplaintId).IsUnique();
            entity.HasOne(a => a.Complaint).WithOne().HasForeignKey<ComplaintGuestAccess>(a => a.ComplaintId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ComplaintAssignmentHistory>(entity =>
        {
            entity.Property(h => h.Reason).HasMaxLength(500);
            entity.HasIndex(h => new { h.ComplaintId, h.OccurredAt });
            entity.HasOne<Organization>().WithMany().HasForeignKey(h => h.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Complaint>().WithMany().HasForeignKey(h => h.ComplaintId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<User>().WithMany().HasForeignKey(h => h.PreviousAssigneeUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(h => h.AssignedToUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(h => h.AssignedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ComplaintLifecycleHistory>(entity =>
        {
            entity.Property(h => h.EventType).HasMaxLength(50).IsRequired();
            entity.Property(h => h.Reason).HasMaxLength(500);
            entity.Property(h => h.ResolutionSummary).HasMaxLength(4000);
            entity.HasIndex(h => new { h.ComplaintId, h.OccurredAt });
            entity.HasIndex(h => h.OrganizationId);
            entity.HasOne<Organization>().WithMany().HasForeignKey(h => h.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Complaint>().WithMany().HasForeignKey(h => h.ComplaintId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<WorkflowState>().WithMany().HasForeignKey(h => h.FromWorkflowStateId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<WorkflowState>().WithMany().HasForeignKey(h => h.ToWorkflowStateId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(h => h.ActorUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OrganizationPriorityOption>(entity =>
        {
            entity.HasKey(option => new { option.OrganizationId, option.Priority });
            entity.Property(option => option.Priority).HasMaxLength(20);
            entity.Property(option => option.Label).HasMaxLength(50).IsRequired();
            entity.Property(option => option.Description).HasMaxLength(250);
            entity.HasOne<Organization>().WithMany()
                .HasForeignKey(option => option.OrganizationId);
        });

        modelBuilder.Entity<ComplaintPriorityHistory>(entity =>
        {
            entity.Property(h => h.PreviousPriority).HasMaxLength(20).IsRequired();
            entity.Property(h => h.NewPriority).HasMaxLength(20).IsRequired();
            entity.Property(h => h.Reason).HasMaxLength(500);
            entity.HasIndex(h => new { h.ComplaintId, h.OccurredAt });
            entity.HasIndex(h => h.OrganizationId);
            entity.HasOne<Organization>().WithMany().HasForeignKey(h => h.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Complaint>().WithMany().HasForeignKey(h => h.ComplaintId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<User>().WithMany().HasForeignKey(h => h.ChangedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ComplaintMessage>(entity =>
        {
            entity.Property(m => m.MessageType).HasMaxLength(30).IsRequired();
            entity.Property(m => m.Body).HasMaxLength(5000).IsRequired();
            entity.Property(m => m.GuestAuthorName).HasMaxLength(200);
            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_ComplaintMessages_MessageType", "[MessageType] IN ('PublicReply', 'InternalNote', 'ComplainantResponse')");
                t.HasCheckConstraint("CK_ComplaintMessages_BodyLength", "DATALENGTH([Body]) <= 10000");
            });
            entity.HasIndex(m => new { m.ComplaintId, m.CreatedAt, m.Id });
            entity.HasIndex(m => m.OrganizationId);
            entity.HasOne<Organization>().WithMany().HasForeignKey(m => m.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Complaint>().WithMany().HasForeignKey(m => m.ComplaintId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<User>().WithMany().HasForeignKey(m => m.AuthorUserId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ComplaintAttachment>(entity =>
        {
            entity.Property(a => a.StorageKey).HasMaxLength(64);
            entity.Property(a => a.OriginalFileName).HasMaxLength(255).IsRequired();
            entity.Property(a => a.ContentType).HasMaxLength(100).IsRequired();
            entity.Property(a => a.Sha256Hash).HasMaxLength(64).IsRequired();
            entity.Property(a => a.Visibility).HasMaxLength(20).HasDefaultValue("Public").IsRequired();
            entity.Property(a => a.DeletionReason).HasMaxLength(500);
            entity.ToTable(t =>
            {
                t.HasCheckConstraint("CK_ComplaintAttachments_Visibility", "[Visibility] IN ('Public', 'Internal')");
                t.HasCheckConstraint("CK_ComplaintAttachments_ContentType", "[ContentType] IN ('application/pdf', 'image/png', 'image/jpeg', 'text/plain; charset=utf-8')");
                t.HasCheckConstraint("CK_ComplaintAttachments_SizeBytes", "[SizeBytes] > 0 AND [SizeBytes] <= 10485760");
            });
            entity.HasIndex(a => new { a.ComplaintId, a.CreatedAt, a.Id });
            entity.HasIndex(a => new { a.ComplaintId, a.OrganizationId });
            entity.HasIndex(a => new { a.DeletedAt, a.PurgedAt });
            entity.HasIndex(a => a.OrganizationId);
            entity.HasIndex(a => a.StorageKey).IsUnique().HasFilter("[StorageKey] IS NOT NULL");
            entity.HasOne<Organization>().WithMany().HasForeignKey(a => a.OrganizationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Complaint>().WithMany()
                .HasForeignKey(a => new { a.ComplaintId, a.OrganizationId })
                .HasPrincipalKey(c => new { c.Id, c.OrganizationId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(a => a.UploadedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(a => a.DeletedByUserId).OnDelete(DeleteBehavior.Restrict);
        });

        // Complaint configuration
        modelBuilder.Entity<Complaint>(entity =>
        {
            // Composite principal key lets child records enforce tenant/complaint consistency in SQL Server.
            entity.HasAlternateKey(c => new { c.Id, c.OrganizationId });
            entity.Property(c => c.IsAnonymous).HasDefaultValue(false);
            entity.HasIndex(c => c.SubmittedAt)
                .HasDatabaseName("IX_Complaints_AnonymousRetention")
                .HasFilter("[IsAnonymous] = 1 AND [AnonymousContentPurgedAt] IS NULL")
                .IncludeProperties(c => new { c.OrganizationId, c.AnonymousContentPurgedAt });
            entity.ToTable(t => t.HasCheckConstraint("CK_Complaints_AnonymousIdentity",
                "[IsAnonymous] = 0 OR ([SubmittedByUserId] IS NULL AND [GuestName] IS NULL AND [GuestEmail] IS NULL)"));
            entity.Property(c => c.PublicReference)
                .HasMaxLength(40);

            entity.HasIndex(c => c.PublicReference)
                .IsUnique()
                .HasFilter("[PublicReference] IS NOT NULL");

            entity.Property(c => c.Subject)
                .HasMaxLength(200)
                .IsRequired();

                entity.HasOne(c => c.CurrentState)
                 .WithMany()
                 .HasForeignKey(c => c.WorkflowStateId)
                 .OnDelete(DeleteBehavior.Restrict);

            entity.Property(c => c.Description)
                .HasMaxLength(5000)
                .IsRequired();

            entity.Property(c => c.Status)
                .HasMaxLength(50)
                .IsRequired();
            entity.Property(c => c.Priority).HasMaxLength(20).HasDefaultValue("Normal").IsRequired();
            entity.ToTable(t => t.HasCheckConstraint("CK_Complaints_Priority", "[Priority] IN ('Low', 'Normal', 'High', 'Urgent')"));
            entity.Property(c => c.ResolutionSummary).HasMaxLength(4000);

            entity.Property(c => c.GuestName)
                .HasMaxLength(200);

            entity.Property(c => c.GuestEmail)
                .HasMaxLength(320);

            entity.Property(c => c.TermsVersion)
                .HasMaxLength(40);

            entity.HasOne(c => c.Organization)
                .WithMany()
                .HasForeignKey(c => c.OrganizationId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(c => c.AssignedToUser).WithMany().HasForeignKey(c => c.AssignedToUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(c => c.ResolvedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(c => c.ClosedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(c => c.LastReopenedByUserId).OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(c => c.SubmittedByUser)
                .WithMany()
                .HasForeignKey(c => c.SubmittedByUserId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(c => new
            {
                c.OrganizationId,
                c.SubmittedAt
            });
        });
    }
}

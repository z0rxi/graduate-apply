using Aasu.GraduateApply.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Aasu.GraduateApply.Data;

/// <summary>
/// The database. One model for both providers; <see cref="SqliteAppDbContext"/> and <see cref="SqlServerAppDbContext"/>
/// exist only so each provider has its own migrations (Data/Migrations/Sqlite and Data/Migrations/SqlServer).
/// </summary>
public class AppDbContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<Applicant> Applicants => Set<Applicant>();
    public DbSet<Application> Applications => Set<Application>();
    public DbSet<ApplicationDocument> Documents => Set<ApplicationDocument>();
    public DbSet<ApplicationEvent> Events => Set<ApplicationEvent>();
    public DbSet<StaffUser> Staff => Set<StaffUser>();

    public DbSet<StaffRoleGrant> RoleGrants => Set<StaffRoleGrant>();
    public DbSet<AdmissionCycle> Cycles => Set<AdmissionCycle>();
    public DbSet<ProgramIntake> Intakes => Set<ProgramIntake>();
    public DbSet<ApplicationAssignment> Assignments => Set<ApplicationAssignment>();
    public DbSet<ConflictOfInterest> Conflicts => Set<ConflictOfInterest>();
    public DbSet<DocumentReview> DocumentReviews => Set<DocumentReview>();
    public DbSet<CorrectionRequest> Corrections => Set<CorrectionRequest>();
    public DbSet<CorrectionRequestItem> CorrectionItems => Set<CorrectionRequestItem>();
    public DbSet<AcademicEvaluation> Evaluations => Set<AcademicEvaluation>();
    public DbSet<EvaluationScore> EvaluationScores => Set<EvaluationScore>();
    public DbSet<ApplicationReview> Reviews => Set<ApplicationReview>();
    public DbSet<Interview> Interviews => Set<Interview>();
    public DbSet<InterviewParticipant> InterviewParticipants => Set<InterviewParticipant>();
    public DbSet<AdmissionDecision> Decisions => Set<AdmissionDecision>();
    public DbSet<AdmissionOffer> Offers => Set<AdmissionOffer>();
    public DbSet<AdmissionCondition> Conditions => Set<AdmissionCondition>();
    public DbSet<WaitlistEntry> Waitlist => Set<WaitlistEntry>();
    public DbSet<Enrollment> Enrollments => Set<Enrollment>();
    public DbSet<ApplicationComment> Comments => Set<ApplicationComment>();
    public DbSet<WorkflowDefinition> Workflows => Set<WorkflowDefinition>();
    public DbSet<WorkflowDefinitionVersion> WorkflowVersions => Set<WorkflowDefinitionVersion>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationTemplate> NotificationTemplates => Set<NotificationTemplate>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<SystemSetting> Settings => Set<SystemSetting>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // Every timestamp is stored in UTC and read back as UTC, so the browser shows local time correctly.
        builder.Properties<DateTime>().HaveConversion<UtcConverter>();
        builder.Properties<DateTime?>().HaveConversion<UtcConverter>();
        builder.Properties<string>().HaveMaxLength(256);
        // Statuses and other enums are stored by name, so the database reads on its own and survives reordering.
        builder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        const int Note = 2000, Long = 4000;

        b.Entity<Applicant>(e =>
        {
            e.HasIndex(x => x.CivilId).IsUnique();
            e.HasIndex(x => x.NormalizedEmail).IsUnique();
            e.Property(x => x.CivilId).HasMaxLength(12);
            e.Property(x => x.PasswordHash).HasMaxLength(512);
            e.Ignore(x => x.Application);
            e.HasMany(x => x.Applications).WithOne(x => x.Applicant)
                .HasForeignKey(x => x.ApplicantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Application>(e =>
        {
            e.HasIndex(x => new { x.ApplicantId, x.CycleId }).IsUnique();   // one application per applicant per cycle
            e.HasIndex(x => new { x.CycleId, x.Number }).IsUnique();
            e.HasIndex(x => x.Reference).IsUnique();
            e.HasIndex(x => x.SubmittedAt);
            e.HasIndex(x => new { x.Program, x.Stage });
            e.HasIndex(x => new { x.Status, x.StatusChangedAt });
            e.HasIndex(x => new { x.CycleId, x.Program, x.Status });
            e.HasIndex(x => x.Department);
            e.Property(x => x.DataJson).HasMaxLength(16_000);
            e.Property(x => x.SearchText).HasMaxLength(1024);
            e.Property(x => x.Declarations).HasMaxLength(8);
            e.Property(x => x.Department).HasMaxLength(40);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasOne(x => x.Cycle).WithMany().HasForeignKey(x => x.CycleId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne<WorkflowDefinitionVersion>().WithMany().HasForeignKey(x => x.WorkflowVersionId).OnDelete(DeleteBehavior.NoAction);
            e.HasMany(x => x.Documents).WithOne(x => x.Application)
                .HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Events).WithOne()
                .HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Assignments).WithOne(x => x.Application)
                .HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Interviews).WithOne(x => x.Application)
                .HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Offers).WithOne().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Conditions).WithOne().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ApplicationDocument>(e =>
        {
            e.HasIndex(x => new { x.ApplicationId, x.Key });
            e.Property(x => x.ReviewReason).HasMaxLength(Note);
        });

        b.Entity<ApplicationEvent>(e =>
        {
            e.HasIndex(x => x.ApplicationId);
            e.HasIndex(x => x.At);
            e.Property(x => x.Reason).HasMaxLength(Note);
            e.Property(x => x.PublicNote).HasMaxLength(Note);
            e.Property(x => x.DataJson).HasMaxLength(Note);
        });

        b.Entity<StaffUser>(e =>
        {
            e.HasIndex(x => x.NormalizedUserName).IsUnique();
            e.Property(x => x.PasswordHash).HasMaxLength(512);
            e.Property(x => x.CivilId).HasMaxLength(12);
            e.HasMany(x => x.Grants).WithOne(x => x.StaffUser).HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<StaffRoleGrant>(e =>
        {
            e.HasIndex(x => new { x.StaffUserId, x.Role });
            e.Property(x => x.Role).HasMaxLength(40);
            e.Property(x => x.Department).HasMaxLength(40);
            e.Property(x => x.Program).HasMaxLength(40);
        });

        b.Entity<AdmissionCycle>(e =>
        {
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Name).HasMaxLength(40);
            e.Property(x => x.AcademicYear).HasMaxLength(20);
            e.Property(x => x.Semester).HasMaxLength(20);
            e.Property(x => x.ReferencePrefix).HasMaxLength(40);
        });

        b.Entity<ProgramIntake>(e =>
        {
            e.HasIndex(x => new { x.CycleId, x.Program }).IsUnique();
            e.Property(x => x.Program).HasMaxLength(40);
            e.Property(x => x.Department).HasMaxLength(40);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasOne<AdmissionCycle>().WithMany().HasForeignKey(x => x.CycleId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ApplicationAssignment>(e =>
        {
            e.HasIndex(x => new { x.ApplicationId, x.Kind, x.EndedAt });
            e.HasIndex(x => new { x.StaffUserId, x.Kind, x.EndedAt });
            e.Property(x => x.Reason).HasMaxLength(Note);
            e.Property(x => x.EndReason).HasMaxLength(Note);
            e.HasOne(x => x.StaffUser).WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.NoAction);
        });

        b.Entity<ConflictOfInterest>(e =>
        {
            e.HasIndex(x => new { x.StaffUserId, x.ApplicantId });
            e.Property(x => x.Reason).HasMaxLength(Note);
            e.HasOne<StaffUser>().WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Applicant>().WithMany().HasForeignKey(x => x.ApplicantId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<DocumentReview>(e =>
        {
            e.HasIndex(x => x.DocumentId);
            e.HasIndex(x => x.ApplicationId);
            e.Property(x => x.Reason).HasMaxLength(Note);
            e.Property(x => x.InternalNote).HasMaxLength(Note);
            e.HasOne<Application>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ApplicationDocument>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.NoAction);
        });

        b.Entity<CorrectionRequest>(e =>
        {
            e.HasIndex(x => new { x.ApplicationId, x.Status });
            e.Property(x => x.Instructions).HasMaxLength(Note);
            e.Property(x => x.InternalNote).HasMaxLength(Note);
            e.HasOne<Application>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.CorrectionRequestId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<CorrectionRequestItem>(e =>
        {
            e.Property(x => x.Key).HasMaxLength(40);
            e.Property(x => x.Instructions).HasMaxLength(Note);
            e.Property(x => x.PreviousValue).HasMaxLength(600);
            e.Property(x => x.NewValue).HasMaxLength(600);
        });

        b.Entity<AcademicEvaluation>(e =>
        {
            e.HasIndex(x => x.ApplicationId);
            e.HasIndex(x => x.AssignmentId).IsUnique();   // one evaluation per reviewer assignment
            e.Property(x => x.Comments).HasMaxLength(Long);
            e.HasOne<Application>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ApplicationAssignment>().WithMany().HasForeignKey(x => x.AssignmentId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne(x => x.Reviewer).WithMany().HasForeignKey(x => x.ReviewerId).OnDelete(DeleteBehavior.NoAction);
            e.HasMany(x => x.Scores).WithOne().HasForeignKey(x => x.EvaluationId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<EvaluationScore>(e =>
        {
            e.HasIndex(x => new { x.EvaluationId, x.CriterionKey }).IsUnique();
            e.Property(x => x.CriterionKey).HasMaxLength(40);
        });

        b.Entity<ApplicationReview>(e =>
        {
            e.HasIndex(x => new { x.ApplicationId, x.Kind, x.IsCurrent });
            e.Property(x => x.Comments).HasMaxLength(Long);
            e.HasOne<Application>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Reviewer).WithMany().HasForeignKey(x => x.ReviewerId).OnDelete(DeleteBehavior.NoAction);
        });

        b.Entity<Interview>(e =>
        {
            e.HasIndex(x => new { x.ApplicationId, x.Status });
            e.HasIndex(x => x.StartsAt);
            e.Property(x => x.TimeZone).HasMaxLength(60);
            e.Property(x => x.Location).HasMaxLength(300);
            e.Property(x => x.MeetingUrl).HasMaxLength(500);
            e.Property(x => x.CancelReason).HasMaxLength(Note);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.Ignore(x => x.EndsAt);
            e.HasMany(x => x.Participants).WithOne(x => x.Interview).HasForeignKey(x => x.InterviewId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<InterviewParticipant>(e =>
        {
            e.HasIndex(x => new { x.InterviewId, x.StaffUserId }).IsUnique();
            e.HasIndex(x => x.StaffUserId);
            e.Property(x => x.Comments).HasMaxLength(Long);
            e.HasOne(x => x.StaffUser).WithMany().HasForeignKey(x => x.StaffUserId).OnDelete(DeleteBehavior.NoAction);
        });

        b.Entity<AdmissionDecision>(e =>
        {
            e.HasIndex(x => new { x.ApplicationId, x.IsCurrent });
            e.Property(x => x.InternalJustification).HasMaxLength(Long);
            e.Property(x => x.ApplicantMessage).HasMaxLength(Long);
            e.HasOne<Application>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<AdmissionOffer>(e =>
        {
            e.HasIndex(x => new { x.Status, x.ExpiresAt });
            e.HasOne(x => x.Decision).WithMany().HasForeignKey(x => x.DecisionId).OnDelete(DeleteBehavior.NoAction);
        });

        b.Entity<AdmissionCondition>(e =>
        {
            e.HasIndex(x => new { x.Status, x.Deadline });
            e.HasOne(x => x.EvidenceDocument).WithMany().HasForeignKey(x => x.EvidenceDocumentId).OnDelete(DeleteBehavior.NoAction);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Description).HasMaxLength(Note);
            e.Property(x => x.EvidenceNote).HasMaxLength(Note);
            e.Property(x => x.ReviewerComments).HasMaxLength(Note);
            e.Property(x => x.ApplicantFeedback).HasMaxLength(Note);
        });

        b.Entity<WaitlistEntry>(e =>
        {
            e.HasIndex(x => new { x.CycleId, x.Program, x.Status, x.Rank });
            e.HasIndex(x => x.ApplicationId);
            e.Property(x => x.Program).HasMaxLength(40);
            e.HasOne<Application>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Enrollment>(e =>
        {
            e.HasIndex(x => x.ApplicationId).IsUnique();
            e.HasIndex(x => x.StudentId).IsUnique();
            e.Property(x => x.StudentId).HasMaxLength(20);
            e.Property(x => x.Notes).HasMaxLength(Note);
            e.HasOne<Application>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<ApplicationComment>(e =>
        {
            e.HasIndex(x => new { x.ApplicationId, x.CreatedAt });
            e.Property(x => x.Body).HasMaxLength(Long);
            e.HasOne<Application>().WithMany().HasForeignKey(x => x.ApplicationId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<WorkflowDefinition>(e =>
        {
            e.HasIndex(x => x.Program);
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Program).HasMaxLength(40);
            e.HasMany(x => x.Versions).WithOne().HasForeignKey(x => x.DefinitionId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<WorkflowDefinitionVersion>(e =>
        {
            e.HasIndex(x => new { x.DefinitionId, x.Number }).IsUnique();
            e.Property(x => x.SettingsJson).HasMaxLength(16_000);
            e.Property(x => x.Note).HasMaxLength(Note);
        });

        b.Entity<Notification>(e =>
        {
            e.HasIndex(x => x.DedupKey).IsUnique();
            e.HasIndex(x => new { x.Channel, x.Status, x.NextAttemptAt });
            e.HasIndex(x => new { x.ApplicantId, x.Channel });
            e.HasIndex(x => new { x.StaffUserId, x.Channel });
            e.Property(x => x.DedupKey).HasMaxLength(300);
            e.Property(x => x.Event).HasMaxLength(60);
            e.Property(x => x.Subject).HasMaxLength(400);
            e.Property(x => x.Body).HasMaxLength(Long * 2);
            e.Property(x => x.LastError).HasMaxLength(500);
        });

        b.Entity<NotificationTemplate>(e =>
        {
            e.HasIndex(x => x.Event).IsUnique();
            e.Property(x => x.Event).HasMaxLength(60);
            e.Property(x => x.SubjectAr).HasMaxLength(200);
            e.Property(x => x.SubjectEn).HasMaxLength(200);
            e.Property(x => x.BodyAr).HasMaxLength(Long);
            e.Property(x => x.BodyEn).HasMaxLength(Long);
        });

        b.Entity<AuditLog>(e =>
        {
            e.HasIndex(x => x.At);
            e.HasIndex(x => new { x.EntityType, x.EntityId });
            e.Property(x => x.DataJson).HasMaxLength(Long);
        });

        b.Entity<IdempotencyRecord>(e =>
        {
            e.HasIndex(x => new { x.Scope, x.Key }).IsUnique();
            e.HasIndex(x => x.CreatedAt);
            e.Property(x => x.Scope).HasMaxLength(200);
            e.Property(x => x.Key).HasMaxLength(100);
            e.Property(x => x.RequestHash).HasMaxLength(64);
            e.Property(x => x.ResponseJson).HasMaxLength(64_000);
        });

        b.Entity<SystemSetting>(e =>
        {
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(100);
            e.Property(x => x.Value).HasMaxLength(Note);
        });
    }

    /* ---------- history is append-only ---------- */

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardHistory();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        GuardHistory();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>History rows can be added, never changed or removed, during ordinary operation.</summary>
    private void GuardHistory()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Modified or EntityState.Deleted)) continue;
            if (entry.Entity is ApplicationEvent or AuditLog or DocumentReview or WorkflowDefinitionVersion or EvaluationScore)
                throw new InvalidOperationException($"{entry.Entity.GetType().Name} rows are append-only.");
        }
    }

    public sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}

public sealed class SqliteAppDbContext(DbContextOptions<SqliteAppDbContext> options) : AppDbContext(options);

public sealed class SqlServerAppDbContext(DbContextOptions<SqlServerAppDbContext> options) : AppDbContext(options);

/// <summary>Used only by "dotnet ef migrations add"; the running application configures the context in Program.cs.</summary>
public sealed class SqliteDesignTimeFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<SqliteAppDbContext>
{
    public SqliteAppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite("Data Source=design-time.db").Options);
}

/// <summary>Used only by "dotnet ef migrations add"; no server is contacted.</summary>
public sealed class SqlServerDesignTimeFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<SqlServerAppDbContext>
{
    public SqlServerAppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<SqlServerAppDbContext>().UseSqlServer("Server=.;Database=design-time;Trusted_Connection=True").Options);
}

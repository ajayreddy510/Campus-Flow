using CampusFlow.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CampusFlow.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<StudentProfile> Students => Set<StudentProfile>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<UserToken> UserTokens => Set<UserToken>();
    public DbSet<AppSecret> Secrets => Set<AppSecret>();
    public DbSet<PlacementDrive> Drives => Set<PlacementDrive>();
    public DbSet<DriveStage> Stages => Set<DriveStage>();
    public DbSet<DriveRegistration> Registrations => Set<DriveRegistration>();
    public DbSet<StageEvent> StageEvents => Set<StageEvent>();
    public DbSet<DriveResponse> DriveResponses => Set<DriveResponse>();
    public DbSet<Assessment> Assessments => Set<Assessment>();
    public DbSet<Question> Questions => Set<Question>();
    public DbSet<AssessmentAttempt> Attempts => Set<AssessmentAttempt>();
    public DbSet<AttemptAnswer> AttemptAnswers => Set<AttemptAnswer>();
    public DbSet<InterviewSession> Interviews => Set<InterviewSession>();
    public DbSet<InterviewAnswer> InterviewAnswers => Set<InterviewAnswer>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<Lesson> Lessons => Set<Lesson>();
    public DbSet<LessonProgress> LessonProgress => Set<LessonProgress>();
    public DbSet<InterviewSlot> InterviewSlots => Set<InterviewSlot>();
    public DbSet<Offer> Offers => Set<Offer>();
    public DbSet<OfferLetter> OfferLetters => Set<OfferLetter>();
    public DbSet<ResumeFile> Resumes => Set<ResumeFile>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Broadcast> Broadcasts => Set<Broadcast>();
    public DbSet<PushSubscriptionRecord> PushSubscriptions => Set<PushSubscriptionRecord>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // PostgreSQL only accepts UTC, and SQLite loses the kind, so normalise in one place.
        builder.Properties<DateTime>().HaveConversion<UtcConverter>();
        builder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(30);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.Email).HasMaxLength(200);
            e.Property(x => x.FullName).HasMaxLength(150);
            e.HasOne(x => x.Student).WithOne(x => x.User).HasForeignKey<StudentProfile>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<StudentProfile>(e =>
        {
            e.HasKey(x => x.UserId);
            e.HasIndex(x => x.RollNumber).IsUnique();
            e.Property(x => x.RollNumber).HasMaxLength(40);
        });
        b.Entity<RefreshToken>().HasIndex(x => x.TokenHash).IsUnique();
        b.Entity<UserToken>().HasIndex(x => x.TokenHash).IsUnique();
        b.Entity<AppSecret>().HasKey(x => x.Name);

        b.Entity<PlacementDrive>(e =>
        {
            e.Ignore(x => x.DisplayName);
            e.HasIndex(x => new { x.Status, x.RegistrationDeadline });
            e.HasMany(x => x.Stages).WithOne().HasForeignKey(x => x.DriveId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Registrations).WithOne(x => x.Drive).HasForeignKey(x => x.DriveId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<DriveRegistration>(e =>
        {
            e.HasIndex(x => new { x.DriveId, x.StudentId }).IsUnique();
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.CurrentStage).WithMany().HasForeignKey(x => x.CurrentStageId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.History).WithOne().HasForeignKey(x => x.RegistrationId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<DriveResponse>(e =>
        {
            e.HasKey(x => new { x.DriveId, x.StudentId });
            e.HasOne<PlacementDrive>().WithMany().HasForeignKey(x => x.DriveId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<StudentProfile>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<InterviewSlot>(e =>
        {
            e.Ignore(x => x.EndsAt);
            e.Property(x => x.Place).HasMaxLength(300);
            // One time per candidate and stage; free slots have no registration and do not count.
            e.HasIndex(x => new { x.StageId, x.RegistrationId }).IsUnique();
            e.HasIndex(x => x.StartsAt);
            e.HasOne(x => x.Drive).WithMany().HasForeignKey(x => x.DriveId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Stage).WithMany().HasForeignKey(x => x.StageId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Registration).WithMany().HasForeignKey(x => x.RegistrationId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<Offer>(e =>
        {
            e.HasKey(x => x.RegistrationId);
            e.Property(x => x.RegistrationId).ValueGeneratedNever();
            e.Ignore(x => x.IsLive);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasIndex(x => new { x.Status, x.RespondBy });
            e.HasOne(x => x.Registration).WithOne(x => x.Offer).HasForeignKey<Offer>(x => x.RegistrationId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<OfferLetter>(e =>
        {
            e.HasKey(x => x.RegistrationId);
            e.Property(x => x.RegistrationId).ValueGeneratedNever();
            e.HasOne<Offer>().WithOne().HasForeignKey<OfferLetter>(x => x.RegistrationId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ResumeFile>(e =>
        {
            e.HasKey(x => x.StudentId);
            e.Property(x => x.StudentId).ValueGeneratedNever();
            e.Property(x => x.FileName).HasMaxLength(150);
            e.HasOne<StudentProfile>().WithOne().HasForeignKey<ResumeFile>(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Assessment>(e =>
        {
            e.HasOne(x => x.Drive).WithMany().HasForeignKey(x => x.DriveId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Questions).WithOne().HasForeignKey(x => x.AssessmentId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Attempts).WithOne(x => x.Assessment).HasForeignKey(x => x.AssessmentId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AssessmentAttempt>(e =>
        {
            e.HasIndex(x => new { x.AssessmentId, x.StudentId, x.Number }).IsUnique();
            e.HasOne(x => x.Student).WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Answers).WithOne().HasForeignKey(x => x.AttemptId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<AttemptAnswer>().HasIndex(x => new { x.AttemptId, x.QuestionId }).IsUnique();

        b.Entity<InterviewSession>(e =>
        {
            e.HasIndex(x => x.StudentId);
            e.HasOne<StudentProfile>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Answers).WithOne().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Course>(e =>
        {
            e.HasOne(x => x.Drive).WithMany().HasForeignKey(x => x.DriveId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Assessment).WithMany().HasForeignKey(x => x.AssessmentId).OnDelete(DeleteBehavior.SetNull);
            e.HasMany(x => x.Lessons).WithOne().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<LessonProgress>(e =>
        {
            e.HasKey(x => new { x.StudentId, x.LessonId });
            e.HasOne(x => x.Lesson).WithMany().HasForeignKey(x => x.LessonId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<StudentProfile>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Notification>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<PushSubscriptionRecord>(e =>
        {
            e.HasIndex(x => x.Endpoint).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<OutboxMessage>().HasIndex(x => new { x.Status, x.NextAttemptAt });
    }

    private class UtcConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : DateTime.SpecifyKind(v, DateTimeKind.Utc),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
}

/// <summary>Lets "dotnet ef migrations add" run without a database. Migrations target PostgreSQL.</summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=localhost;Database=campusflow").Options);
}

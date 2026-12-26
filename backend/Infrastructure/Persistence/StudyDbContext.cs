using EstudaConcursos.Domain;
using EstudaConcursos.Application.Abstractions;
using EstudaConcursos.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace EstudaConcursos.Infrastructure;

public sealed class StudyDbContext(DbContextOptions<StudyDbContext> options) : IdentityDbContext<User>(options), IUnitOfWork
{
    public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
    {
        if (Database.CurrentTransaction is not null) { await operation(cancellationToken); return; }
        await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
        await operation(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // A completion must invalidate snapshots loaded by a concurrent pause/cancel request.
        foreach (var entry in ChangeTracker.Entries<BackgroundJob>().Where(e => e.State == EntityState.Modified &&
            e.Property(x => x.Status).IsModified && !e.Property(x => x.LeaseId).IsModified &&
            e.Entity.Status is JobStatus.Completed or JobStatus.Partial or JobStatus.Failed))
            entry.Entity.LeaseId = Guid.NewGuid();
        return base.SaveChangesAsync(cancellationToken);
    }
    public DbSet<Topic> Topics => Set<Topic>();
    public DbSet<Question> Questions => Set<Question>();
    public DbSet<StudySession> Sessions => Set<StudySession>();
    public DbSet<StudyItem> StudyItems => Set<StudyItem>();
    public DbSet<ExamNotice> Notices => Set<ExamNotice>();
    public DbSet<BackgroundJob> Jobs => Set<BackgroundJob>();
    public DbSet<ExamSource> ExamSources => Set<ExamSource>();
    public DbSet<QuestionReport> Reports => Set<QuestionReport>();
    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);
        b.Entity<User>().Property(x => x.DisplayName).HasMaxLength(100);
        b.Entity<Topic>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(150);
            e.Property(x => x.NormalizedName).HasMaxLength(150);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Topic>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ExamNotice>().WithMany().HasForeignKey(x => x.ContestId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.UserId, x.NormalizedName }).IsUnique().HasFilter("\"ParentId\" IS NULL AND \"ContestId\" IS NULL");
            e.HasIndex(x => new { x.UserId, x.ContestId, x.NormalizedName }).IsUnique().HasFilter("\"ParentId\" IS NULL AND \"ContestId\" IS NOT NULL");
            e.HasIndex(x => new { x.UserId, x.ParentId, x.NormalizedName }).IsUnique().HasFilter("\"ParentId\" IS NOT NULL");
        });
        b.Entity<Question>(e =>
        {
            e.Property(x => x.Fingerprint).HasMaxLength(64);
            e.Property(x => x.Statement).HasMaxLength(20000);
            e.HasOne<ExamNotice>().WithMany().HasForeignKey(x => x.ContestId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.UserId, x.Fingerprint }).IsUnique().HasFilter("\"ContestId\" IS NULL");
            e.HasIndex(x => new { x.UserId, x.ContestId, x.Fingerprint }).IsUnique().HasFilter("\"ContestId\" IS NOT NULL");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Alternatives).WithOne().HasForeignKey(x => x.QuestionId);
            e.HasMany(x => x.Topics).WithOne().HasForeignKey(x => x.QuestionId);
        });
        b.Entity<Alternative>().Property(x => x.Text).HasMaxLength(5000);
        b.Entity<QuestionTopic>(e =>
        {
            e.HasKey(x => new { x.QuestionId, x.TopicId });
            e.HasOne<Topic>().WithMany().HasForeignKey(x => x.TopicId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<StudySession>(e =>
        {
            e.Property(x => x.SimulationPlan).HasColumnType("jsonb");
            e.HasIndex(x => x.GenerationJobId).IsUnique();
            e.HasOne<ExamNotice>().WithMany().HasForeignKey(x => x.ContestId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.StudySessionId);
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
        });
        b.Entity<StudyItem>(e =>
        {
            e.Property(x => x.Snapshot).HasColumnType("jsonb");
            e.HasIndex(x => new { x.StudySessionId, x.Position }).IsUnique();
            e.HasIndex(x => new { x.StudySessionId, x.QuestionId }).IsUnique();
        });
        b.Entity<ExamNotice>(e =>
        {
            e.Property(x => x.CalendarJson).HasDefaultValue("{}").IsConcurrencyToken();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.UserId, x.Sha256, x.Role }).IsUnique();
            e.HasMany(x => x.Topics).WithOne().HasForeignKey(x => x.ExamNoticeId);
        });
        b.Entity<NoticeTopic>(e =>
        {
            e.HasKey(x => new { x.ExamNoticeId, x.TopicId });
            e.HasOne<Topic>().WithMany().HasForeignKey(x => x.TopicId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<BackgroundJob>(e =>
        {
            e.Property(x => x.LeaseId).IsConcurrencyToken();
            e.Property(x => x.Checkpoint).HasColumnType("jsonb");
            e.Property(x => x.Label).HasMaxLength(150);
            e.HasOne<ExamNotice>().WithMany().HasForeignKey(x => x.ContestId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BackgroundJob>().WithMany().HasForeignKey(x => x.ParentJobId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.Property(x => x.Result).HasColumnType("jsonb");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.Status, x.CreatedAt });
            e.HasIndex(x => new { x.UserId, x.ContestId, x.Kind }).IsUnique()
                .HasFilter("\"ParentJobId\" IS NULL AND \"Kind\" IN (3,4,10) AND \"Status\" IN (0,1)");
        });
        b.Entity<ExamSource>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(300);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<ExamNotice>().WithMany().HasForeignKey(x => x.ContestId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Topic>().WithMany().HasForeignKey(x => x.TopicId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.UserId, x.TopicId, x.Url }).IsUnique();
        });
        b.Entity<QuestionReport>().HasOne<Question>().WithMany().HasForeignKey(x => x.QuestionId).OnDelete(DeleteBehavior.Cascade);
    }
}

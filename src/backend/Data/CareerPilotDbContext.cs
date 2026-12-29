using CareerPilot.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CareerPilot.Api.Data;

/// <summary>
/// Contexto EF Core para o banco SQLite local (careerpilot.db).
/// </summary>
public class CareerPilotDbContext : DbContext
{
    public CareerPilotDbContext(DbContextOptions<CareerPilotDbContext> options)
        : base(options)
    {
    }

    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();
    public DbSet<ProfileQA> ProfileQAs => Set<ProfileQA>();
    public DbSet<JobOffer> JobOffers => Set<JobOffer>();
    public DbSet<AiExecutionLog> AiExecutionLogs => Set<AiExecutionLog>();
    public DbSet<ProjectMilestone> ProjectMilestones => Set<ProjectMilestone>();
    public DbSet<JobPipelineStatusHistory> JobPipelineStatusHistories => Set<JobPipelineStatusHistory>();
    public DbSet<PrepQuestion> PrepQuestions => Set<PrepQuestion>();
    public DbSet<PrepAttempt> PrepAttempts => Set<PrepAttempt>();
    public DbSet<PrepPromotion> PrepPromotions => Set<PrepPromotion>();
    public DbSet<StudyTopic> StudyTopics => Set<StudyTopic>();
    public DbSet<StudyResource> StudyResources => Set<StudyResource>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<UserProfile>(entity =>
        {
            entity.ToTable("UserProfile");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.FullName).HasMaxLength(200);
            entity.Property(e => e.Email).HasMaxLength(200);
            entity.Property(e => e.SourceType).IsRequired().HasMaxLength(50);
            entity.Property(e => e.SourceFileName).HasMaxLength(255);
            entity.Property(e => e.RawText).IsRequired();
        });

        modelBuilder.Entity<ProfileQA>(entity =>
        {
            entity.ToTable("ProfileQA");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Question).IsRequired();
            entity.Property(e => e.Category).HasMaxLength(100);

            entity.HasOne(e => e.UserProfile)
                .WithMany(p => p.QuestionsAndAnswers)
                .HasForeignKey(e => e.UserProfileId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<JobOffer>(entity =>
        {
            entity.ToTable("JobOffers");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Title).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Company).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Url).HasMaxLength(500);
            entity.Property(e => e.Description).IsRequired();
            entity.Property(e => e.FitScore).HasPrecision(5, 2);
            entity.Property(e => e.AnalysisStatus).IsRequired().HasMaxLength(30).HasDefaultValue("UpToDate");
            entity.Property(e => e.ExternalId).HasMaxLength(200);
            entity.HasIndex(e => e.ExternalId).IsUnique();
            entity.Property(e => e.SourceMailbox).HasMaxLength(50);
            entity.Property(e => e.SourcePlatform).HasMaxLength(100);
            entity.Property(e => e.SourceSubject).HasMaxLength(500);
            entity.Property(e => e.PipelineStatus).IsRequired().HasMaxLength(30).HasDefaultValue(PipelineStatuses.Nova);
            entity.Property(e => e.WorkModel).HasMaxLength(50);
            entity.Property(e => e.SeniorityLevel).HasMaxLength(50);
            entity.Property(e => e.ContractType).HasMaxLength(50);
            entity.Property(e => e.JobLanguage).HasMaxLength(30);
            entity.Property(e => e.TriageVerdict).HasMaxLength(50);
            entity.Property(e => e.TriageReason).HasMaxLength(1000);

            entity.HasOne<UserProfile>()
                .WithMany()
                .HasForeignKey(e => e.UserProfileId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<JobPipelineStatusHistory>(entity =>
        {
            entity.ToTable("JobPipelineStatusHistory");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.FromStatus).HasMaxLength(30);
            entity.Property(e => e.ToStatus).IsRequired().HasMaxLength(30);
            entity.Property(e => e.Note).HasMaxLength(500);
            entity.HasIndex(e => e.JobOfferId);

            entity.HasOne<JobOffer>()
                .WithMany()
                .HasForeignKey(e => e.JobOfferId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AiExecutionLog>(entity =>
        {
            entity.ToTable("AiExecutionLogs");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Operation).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Provider).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Model).IsRequired().HasMaxLength(100);
            entity.Property(e => e.EstimatedCostUsd).HasPrecision(12, 6);
        });

        modelBuilder.Entity<PrepQuestion>(entity =>
        {
            entity.ToTable("PrepQuestions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Question).IsRequired();
            entity.Property(e => e.Topic).HasMaxLength(200);
            entity.Property(e => e.Source).IsRequired().HasMaxLength(30);
            entity.Property(e => e.GapTopic).HasMaxLength(200);
            entity.Property(e => e.Language).IsRequired().HasMaxLength(10);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(20);
            entity.HasIndex(e => e.SourceProfileQaId).IsUnique();

            entity.HasOne(e => e.JobOffer)
                .WithMany()
                .HasForeignKey(e => e.JobOfferId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<PrepAttempt>(entity =>
        {
            entity.ToTable("PrepAttempts");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Answer).IsRequired();
            entity.Property(e => e.EvaluationProvider).HasMaxLength(50);
            entity.Property(e => e.EvaluationModel).HasMaxLength(100);
            entity.HasIndex(e => e.PrepQuestionId);

            entity.HasOne(e => e.PrepQuestion)
                .WithMany(q => q.Attempts)
                .HasForeignKey(e => e.PrepQuestionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PrepPromotion>(entity =>
        {
            entity.ToTable("PrepPromotions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.ProposedText).IsRequired();
            entity.Property(e => e.Target).IsRequired().HasMaxLength(30);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(20);
            entity.HasIndex(e => e.PrepAttemptId);

            entity.HasOne(e => e.PrepAttempt)
                .WithMany()
                .HasForeignKey(e => e.PrepAttemptId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StudyTopic>(entity =>
        {
            entity.ToTable("StudyTopics");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Slug).IsRequired().HasMaxLength(100);
            entity.HasIndex(e => e.Slug).IsUnique();
            entity.Property(e => e.Title).IsRequired().HasMaxLength(200);
            entity.Property(e => e.GapDescription).IsRequired();
            entity.Property(e => e.PrepTopic).HasMaxLength(200);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(20);
        });

        modelBuilder.Entity<StudyResource>(entity =>
        {
            entity.ToTable("StudyResources");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Title).IsRequired().HasMaxLength(300);
            entity.Property(e => e.Url).IsRequired().HasMaxLength(500);
            entity.HasIndex(e => e.StudyTopicId);

            entity.HasOne(e => e.StudyTopic)
                .WithMany(t => t.Resources)
                .HasForeignKey(e => e.StudyTopicId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProjectMilestone>(entity =>
        {
            entity.ToTable("ProjectMilestones");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Title).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Description).IsRequired();
            entity.Property(e => e.Category).IsRequired().HasMaxLength(100);
            entity.Property(e => e.Tags).HasMaxLength(300);
        });
    }
}

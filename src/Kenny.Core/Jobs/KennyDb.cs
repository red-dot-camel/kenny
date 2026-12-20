using Kenny.Core.Ai;
using Kenny.Core.Configuration;
using Kenny.Core.Escl;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Core.Jobs;

/// <summary>The SQLite job store.</summary>
public sealed class KennyDb(DbContextOptions<KennyDb> options) : DbContext(options)
{
    /// <summary>
    /// Raised whenever the model changes. Until EF Core migrations exist (before the first deployment), a database with another
    /// version is recreated at start, which discards its jobs.
    /// </summary>
    public const int SchemaVersion = 4;

    public DbSet<Job> Jobs => Set<Job>();
    public DbSet<Cost> Costs => Set<Cost>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        // Enums as text keep the database readable with the sqlite3 shell and safe when members are added.
        configurationBuilder.Properties<JobState>().HaveConversion<string>();
        configurationBuilder.Properties<ScanMode>().HaveConversion<string>();
        configurationBuilder.Properties<ScanProblem>().HaveConversion<string>();
        configurationBuilder.Properties<ProcessingStep>().HaveConversion<string>();
        configurationBuilder.Properties<ProcessingProblem>().HaveConversion<string>();
        configurationBuilder.Properties<OcrEngine>().HaveConversion<string>();
        configurationBuilder.Properties<Ocr.MistralOcrProblem>().HaveConversion<string>();
        configurationBuilder.Properties<CostKind>().HaveConversion<string>();
        configurationBuilder.Properties<AnalysisProblem>().HaveConversion<string>();
        configurationBuilder.Properties<UploadStep>().HaveConversion<string>();
        configurationBuilder.Properties<Paperless.PaperlessProblem>().HaveConversion<string>();
        // SQLite has no DateTimeOffset type. EF's long encodes the clock time and the offset, not UTC ticks, so values sort
        // and compare correctly only when they share an offset: store and query them in UTC (TimeProvider.GetUtcNow).
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<long>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<Job>(job =>
        {
            job.HasKey(j => j.Id);
            job.Property(j => j.Id).HasMaxLength(32);
            job.HasIndex(j => j.State);
        });
        modelBuilder.Entity<Cost>(cost =>
        {
            cost.HasKey(c => c.Id);
            cost.Property(c => c.JobId).HasMaxLength(32);
        });
    }
}

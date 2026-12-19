using Kenny.Core.Configuration;
using Kenny.Core.Escl;
using Microsoft.EntityFrameworkCore;

namespace Kenny.Core.Jobs;

/// <summary>The SQLite job store.</summary>
public sealed class KennyDb(DbContextOptions<KennyDb> options) : DbContext(options)
{
    public DbSet<Job> Jobs => Set<Job>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        // Enums as text keep the database readable with the sqlite3 shell and safe when members are added.
        configurationBuilder.Properties<JobState>().HaveConversion<string>();
        configurationBuilder.Properties<ScanMode>().HaveConversion<string>();
        configurationBuilder.Properties<ScanProblem>().HaveConversion<string>();
        // SQLite has no DateTimeOffset type; UTC ticks sort and compare correctly.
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
    }
}

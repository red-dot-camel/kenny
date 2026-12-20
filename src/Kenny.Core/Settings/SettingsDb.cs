using Microsoft.EntityFrameworkCore;

namespace Kenny.Core.Settings;

/// <summary>
/// The settings database: one row per section, the value as JSON. The schema is meant never to change, so the database is
/// never recreated; new settings go into the JSON of a section.
/// </summary>
public sealed class SettingsDb(DbContextOptions<SettingsDb> options) : DbContext(options)
{
    public DbSet<SettingRow> Settings => Set<SettingRow>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        // SQLite has no DateTimeOffset type. EF's long encodes the clock time and the offset, not UTC ticks, so values sort
        // and compare correctly only when they share an offset: store and query them in UTC (TimeProvider.GetUtcNow).
        configurationBuilder.Properties<DateTimeOffset>().HaveConversion<long>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<SettingRow>(row =>
        {
            row.HasKey(r => r.Key);
            row.Property(r => r.Key).HasMaxLength(64);
        });
    }
}

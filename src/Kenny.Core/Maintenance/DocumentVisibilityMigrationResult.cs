namespace Kenny.Core.Maintenance;

/// <summary>The all-document count and number of documents actually changed.</summary>
public sealed record DocumentVisibilityMigrationResult(
    DocumentVisibilityMigrationStatus Status, int Documents = 0, int Changed = 0)
{
    public static DocumentVisibilityMigrationResult Busy() => new(DocumentVisibilityMigrationStatus.Busy);
    public static DocumentVisibilityMigrationResult Refused() => new(DocumentVisibilityMigrationStatus.Refused);
    public static DocumentVisibilityMigrationResult Failed() => new(DocumentVisibilityMigrationStatus.Failed);
}

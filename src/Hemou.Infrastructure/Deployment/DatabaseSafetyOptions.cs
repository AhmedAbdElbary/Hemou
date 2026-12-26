using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Deployment;

public sealed class DatabaseSafetyOptions
{
    public const string SectionName = "Hemou:Database";

    public bool RequireTls { get; init; }

    [Range(14, 99)]
    public int ExpectedPgMajorVersion { get; init; } = 17;

    public bool RequirePgVector { get; init; } = true;

    public bool PreMigrationBackupRequired { get; init; }

    public string PreMigrationBackupMarkerPath { get; init; } = ".data/backups/pre-migration.marker.json";

    [Range(1, 10080)]
    public int PreMigrationBackupMaxAgeMinutes { get; init; } = 60;
}

using System.Globalization;
using System.Text.Json;
using Hemou.Infrastructure.Deployment;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Persistence;

public sealed class PreMigrationBackupGate(
    IOptions<DatabaseSafetyOptions> safetyOptions,
    TimeProvider timeProvider)
{
    public void Validate(bool hasPendingScripts)
    {
        var safety = safetyOptions.Value;
        if (!safety.PreMigrationBackupRequired || !hasPendingScripts)
            return;

        var markerPath = safety.PreMigrationBackupMarkerPath;
        if (string.IsNullOrWhiteSpace(markerPath) || !File.Exists(markerPath))
        {
            throw new InvalidOperationException(
                $"Pre-migration backup is required before applying pending migrations, but marker file '{markerPath}' was not found. See docs/runbooks/deploy.md.");
        }

        DateTimeOffset completedAtUtc;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(markerPath));
            if (!doc.RootElement.TryGetProperty("completedAtUtc", out var tsProp) ||
                tsProp.ValueKind != JsonValueKind.String ||
                !DateTimeOffset.TryParse(
                    tsProp.GetString(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out completedAtUtc))
            {
                throw new InvalidOperationException(
                    $"Pre-migration backup marker '{markerPath}' is missing a valid 'completedAtUtc' timestamp. See docs/runbooks/deploy.md.");
            }
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"Pre-migration backup marker '{markerPath}' is not valid JSON. See docs/runbooks/deploy.md.",
                ex);
        }

        var age = timeProvider.GetUtcNow() - completedAtUtc;
        if (age > TimeSpan.FromMinutes(safety.PreMigrationBackupMaxAgeMinutes))
        {
            throw new InvalidOperationException(
                $"Pre-migration backup marker '{markerPath}' is stale ({age.TotalMinutes:F1} minutes old; max allowed {safety.PreMigrationBackupMaxAgeMinutes} minutes). See docs/runbooks/deploy.md.");
        }
    }
}

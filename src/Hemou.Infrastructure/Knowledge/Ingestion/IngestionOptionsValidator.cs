using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class IngestionOptionsValidator : IValidateOptions<IngestionOptions>
{
    public ValidateOptionsResult Validate(string? name, IngestionOptions options)
    {
        if (options.LeaseRenewalIntervalSeconds >= options.StaleJobTimeoutSeconds)
        {
            return ValidateOptionsResult.Fail(
                $"{IngestionOptions.SectionName}:LeaseRenewalIntervalSeconds ({options.LeaseRenewalIntervalSeconds}) must be less than StaleJobTimeoutSeconds ({options.StaleJobTimeoutSeconds}).");
        }

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var source in options.Sources)
        {
            if (string.IsNullOrWhiteSpace(source.Name))
                return ValidateOptionsResult.Fail($"{IngestionOptions.SectionName}:Sources requires a non-empty Name.");

            if (!seenNames.Add(source.Name))
                return ValidateOptionsResult.Fail($"Duplicate ingestion source name '{source.Name}'.");

            if (string.IsNullOrWhiteSpace(source.RootPath))
                return ValidateOptionsResult.Fail($"Ingestion source '{source.Name}' requires RootPath.");

            if (string.IsNullOrWhiteSpace(source.IndexProfile))
                return ValidateOptionsResult.Fail($"Ingestion source '{source.Name}' requires IndexProfile.");

            if (source.AllowedPrincipals.Length == 0 || source.AllowedPrincipals.Any(string.IsNullOrWhiteSpace))
                return ValidateOptionsResult.Fail($"Ingestion source '{source.Name}' requires at least one non-empty AllowedPrincipals entry (deny-by-default).");
        }

        return ValidateOptionsResult.Success;
    }
}

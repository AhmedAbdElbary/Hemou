using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Intelligence;

public sealed class DocumentTypeRegistryOptionsValidator : IValidateOptions<DocumentTypeRegistryOptions>
{
    private static readonly HashSet<string> KnownValidatorKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "none",
        "non_empty",
        "drawing_number",
        "revision",
        "date",
        "scale",
        "sheet",
        "cert_number"
    };

    private static readonly HashSet<string> KnownNormalizerKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "none",
        "trim_upper",
        "iso_date",
        "scale",
        "sheet"
    };

    private static readonly HashSet<string> KnownRuleKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "FilenameRegex",
        "TextContains",
        "Extension",
        "HeaderContains"
    };

    public ValidateOptionsResult Validate(string? name, DocumentTypeRegistryOptions options)
    {
        var failures = new List<string>();

        if (options.ConfidenceThreshold is <= 0.0 or > 1.0)
            failures.Add("Hemou:DocumentIntelligence:ConfidenceThreshold must be in (0.0, 1.0].");

        var templateIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var template in options.TitleBlockTemplates)
        {
            if (string.IsNullOrWhiteSpace(template.Id))
            {
                failures.Add("TitleBlockTemplates entries must have a non-empty Id.");
                continue;
            }

            if (!templateIds.Add(template.Id.Trim()))
                failures.Add($"Duplicate TitleBlockTemplate Id '{template.Id}'.");

            var zoneFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var zone in template.Zones)
            {
                if (string.IsNullOrWhiteSpace(zone.FieldName))
                {
                    failures.Add($"TitleBlockTemplate '{template.Id}' contains a zone with an empty FieldName.");
                    continue;
                }

                if (!zoneFields.Add(zone.FieldName.Trim()))
                    failures.Add($"TitleBlockTemplate '{template.Id}' has duplicate zone FieldName '{zone.FieldName}'.");

                if (!IsInUnitInterval(zone.NormalizedLeft) ||
                    !IsInUnitInterval(zone.NormalizedBottom) ||
                    !IsInUnitInterval(zone.NormalizedRight) ||
                    !IsInUnitInterval(zone.NormalizedTop))
                {
                    failures.Add($"TitleBlockTemplate '{template.Id}' zone '{zone.FieldName}' coordinates must be within [0, 1].");
                }
                else if (zone.NormalizedLeft >= zone.NormalizedRight || zone.NormalizedBottom >= zone.NormalizedTop)
                {
                    failures.Add($"TitleBlockTemplate '{template.Id}' zone '{zone.FieldName}' must satisfy Left < Right and Bottom < Top.");
                }
            }
        }

        var typeNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var docType in options.Types)
        {
            if (string.IsNullOrWhiteSpace(docType.Name))
            {
                failures.Add("Types entries must have a non-empty Name.");
                continue;
            }

            if (!typeNames.Add(docType.Name.Trim()))
                failures.Add($"Duplicate document type Name '{docType.Name}'.");

            if (docType.ConfidenceThreshold is <= 0.0 or > 1.0)
                failures.Add($"Document type '{docType.Name}' ConfidenceThreshold must be in (0.0, 1.0].");

            foreach (var rule in docType.ClassifierRules)
            {
                if (!KnownRuleKinds.Contains(rule.Kind))
                    failures.Add($"Document type '{docType.Name}' has unknown classifier rule Kind '{rule.Kind}'.");
                if (string.IsNullOrWhiteSpace(rule.Pattern))
                    failures.Add($"Document type '{docType.Name}' has a classifier rule with an empty Pattern.");
            }

            var fieldNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in docType.FieldSchemas)
            {
                if (string.IsNullOrWhiteSpace(field.Name))
                {
                    failures.Add($"Document type '{docType.Name}' contains a field schema with an empty Name.");
                    continue;
                }

                if (!fieldNames.Add(field.Name.Trim()))
                    failures.Add($"Document type '{docType.Name}' has duplicate field Name '{field.Name}'.");

                if (!string.IsNullOrWhiteSpace(field.ValidatorKey) && !KnownValidatorKeys.Contains(field.ValidatorKey))
                    failures.Add($"Document type '{docType.Name}' field '{field.Name}' references unknown ValidatorKey '{field.ValidatorKey}'.");

                if (!string.IsNullOrWhiteSpace(field.NormalizerKey) && !KnownNormalizerKeys.Contains(field.NormalizerKey))
                    failures.Add($"Document type '{docType.Name}' field '{field.Name}' references unknown NormalizerKey '{field.NormalizerKey}'.");
            }

            foreach (var templateRef in docType.TitleBlockTemplateRefs)
            {
                if (string.IsNullOrWhiteSpace(templateRef) || !templateIds.Contains(templateRef.Trim()))
                    failures.Add($"Document type '{docType.Name}' references unknown TitleBlockTemplate '{templateRef}'.");
            }
        }

        return failures.Count > 0
            ? ValidateOptionsResult.Fail(failures)
            : ValidateOptionsResult.Success;
    }

    private static bool IsInUnitInterval(double value) =>
        !double.IsNaN(value) && !double.IsInfinity(value) && value is >= 0.0 and <= 1.0;
}

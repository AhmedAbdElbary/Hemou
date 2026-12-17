using System.Globalization;
using System.Text.RegularExpressions;
using Hemou.Application.Retrieval.Contracts;

namespace Hemou.Application.Retrieval;

public sealed partial class StructuredQuestionDetector : IStructuredQuestionDetector
{
    public StructuredMetadataQuery? TryDetect(
        string question,
        IReadOnlyCollection<string> callerPrincipals,
        string? source = null,
        bool includeSuperseded = false,
        DateOnly? referenceDate = null)
    {
        if (string.IsNullOrWhiteSpace(question))
            return null;

        var normalized = question.Trim();
        var mentionsCert = normalized.Contains("certificate", StringComparison.OrdinalIgnoreCase);
        var mentionsExpiry = normalized.Contains("expir", StringComparison.OrdinalIgnoreCase);

        if (mentionsCert && mentionsExpiry)
        {
            var days = 30;
            var match = WithinDaysRegex().Match(normalized);
            if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed >= 0 && parsed <= 3650)
                days = parsed;

            return new StructuredMetadataQuery(
                DocumentType: "Certificate",
                Predicates:
                [
                    new StructuredMetadataPredicateDto("expiry_date", "WithinDays", days.ToString(CultureInfo.InvariantCulture))
                ],
                CallerPrincipals: callerPrincipals,
                Source: source,
                IncludeSuperseded: includeSuperseded,
                ReferenceDate: referenceDate);
        }

        return null;
    }

    [GeneratedRegex(@"\b(?:next|within)\s+(\d{1,4})\s+days?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WithinDaysRegex();
}

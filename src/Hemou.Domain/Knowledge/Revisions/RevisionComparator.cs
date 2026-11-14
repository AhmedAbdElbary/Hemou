using System.Globalization;
using System.Text.RegularExpressions;

namespace Hemou.Domain.Knowledge.Revisions;

public sealed partial class RevisionComparator(IReadOnlyList<string[]>? configuredSchemes = null)
{
    private readonly IReadOnlyList<string[]> _schemes = configuredSchemes ?? [];

    public RevisionParseResult Parse(string? rawLabel)
    {
        if (string.IsNullOrWhiteSpace(rawLabel))
            return new RevisionParseResult(false, -1, -1, string.Empty);

        var normalized = rawLabel.Trim().ToUpperInvariant();

        // 1. Configured ordered prefix schemes (e.g., P01 < P02 < C01 < C02)
        for (var s = 0; s < _schemes.Count; s++)
        {
            var scheme = _schemes[s];
            for (var i = 0; i < scheme.Length; i++)
            {
                if (string.Equals(scheme[i].Trim(), normalized, StringComparison.OrdinalIgnoreCase))
                    return new RevisionParseResult(true, 1, (s * 1000) + i, normalized);
            }
        }

        // 2. Numeric (0..10+)
        if (NumericRegex().IsMatch(normalized) &&
            int.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num))
        {
            return new RevisionParseResult(true, 2, num, normalized);
        }

        // 3. Alphabetic (A..Z, AA.. where AA > Z)
        if (AlphabeticRegex().IsMatch(normalized))
        {
            var rank = 0;
            foreach (var ch in normalized)
                rank = (rank * 26) + (ch - 'A' + 1);

            return new RevisionParseResult(true, 3, rank, normalized);
        }

        return new RevisionParseResult(false, -1, -1, normalized);
    }

    public int Compare(string? left, string? right)
    {
        var l = Parse(left);
        var r = Parse(right);

        if (!l.IsRecognized && !r.IsRecognized)
            return 0;
        if (!l.IsRecognized)
            return -1;
        if (!r.IsRecognized)
            return 1;

        var kindCmp = l.KindRank.CompareTo(r.KindRank);
        return kindCmp != 0 ? kindCmp : l.OrderValue.CompareTo(r.OrderValue);
    }

    [GeneratedRegex(@"^\d{1,6}$")]
    private static partial Regex NumericRegex();

    [GeneratedRegex(@"^[A-Z]{1,4}$")]
    private static partial Regex AlphabeticRegex();
}

using System.Globalization;
using System.Text.RegularExpressions;
using Hemou.Domain.Knowledge.Intelligence;

namespace Hemou.Infrastructure.Knowledge.Extraction;

public sealed partial class FieldValidatorRegistry
{
    private static readonly TimeSpan CustomRegexTimeout = TimeSpan.FromMilliseconds(200);

    public static bool IsKnownValidatorKey(string? key) => FieldSchemaKeys.IsKnownValidatorKey(key);

    public (bool IsValid, string? NormalizedValue) ValidateAndNormalize(
        string rawValue,
        string? validatorKey,
        string? normalizerKey,
        string? validationRegex = null)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
            return (false, null);

        var trimmed = rawValue.Trim();
        var isValid = (validatorKey?.Trim().ToLowerInvariant()) switch
        {
            null or "" or "none" => true,
            "non_empty" => !string.IsNullOrWhiteSpace(trimmed),
            "drawing_number" => DrawingNumberRegex().IsMatch(trimmed),
            "revision" => RevisionRegex().IsMatch(trimmed),
            "date" => TryParseDate(trimmed, out _),
            "scale" => ScaleRegex().IsMatch(trimmed),
            "sheet" => SheetRegex().IsMatch(trimmed),
            "cert_number" => CertNumberRegex().IsMatch(trimmed),
            _ => false
        };

        if (isValid && !string.IsNullOrWhiteSpace(validationRegex))
            isValid = TryMatchCustomRegex(trimmed, validationRegex);

        var normalized = (normalizerKey?.Trim().ToLowerInvariant()) switch
        {
            "trim_upper" => trimmed.ToUpperInvariant(),
            "iso_date" => TryParseDate(trimmed, out var d) ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : trimmed,
            "scale" => Regex.Replace(trimmed.ToUpperInvariant(), @"\s+", string.Empty),
            "sheet" => Regex.Replace(trimmed.ToLowerInvariant(), @"\s+", " "),
            _ => trimmed
        };

        return (isValid, normalized);
    }

    private static bool TryMatchCustomRegex(string value, string pattern)
    {
        try
        {
            return Regex.IsMatch(value, pattern, RegexOptions.CultureInvariant, CustomRegexTimeout);
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static bool TryParseDate(string value, out DateOnly date)
    {
        string[] formats = ["yyyy-MM-dd", "dd/MM/yyyy", "MM/dd/yyyy", "dd-MMM-yyyy", "yyyy/MM/dd"];
        return DateOnly.TryParseExact(value.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date) ||
               DateOnly.TryParse(value.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9\-_/]{2,40}$")]
    private static partial Regex DrawingNumberRegex();

    [GeneratedRegex(@"^[A-Za-z0-9]{1,8}$")]
    private static partial Regex RevisionRegex();

    [GeneratedRegex(@"^(?:NTS|\d+\s*:\s*\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ScaleRegex();

    [GeneratedRegex(@"^\d+\s+of\s+\d+$", RegexOptions.IgnoreCase)]
    private static partial Regex SheetRegex();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9\-_/]{2,40}$")]
    private static partial Regex CertNumberRegex();
}

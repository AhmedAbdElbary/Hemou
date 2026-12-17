namespace Hemou.Domain.Knowledge.Intelligence;

public static class FieldSchemaKeys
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

    public static bool IsKnownValidatorKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) && KnownValidatorKeys.Contains(key.Trim());

    public static bool IsKnownNormalizerKey(string? key) =>
        !string.IsNullOrWhiteSpace(key) && KnownNormalizerKeys.Contains(key.Trim());
}

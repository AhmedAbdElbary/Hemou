using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hemou.Infrastructure.Security;

/// <summary>
/// Builds provider error messages from the HTTP status and a strictly validated upstream error code only;
/// raw upstream bodies (which may echo credentials or prompts) are never embedded.
/// </summary>
public static partial class UpstreamErrorSanitizer
{
    public static HttpRequestException CreateException(
        string operation,
        HttpStatusCode statusCode,
        string? errorBody,
        string? credential)
    {
        var code = TryGetSafeErrorCode(errorBody, credential);
        var message = code is null
            ? $"{operation} returned HTTP {(int)statusCode}."
            : $"{operation} returned HTTP {(int)statusCode} ({code}).";
        return new HttpRequestException(Scrub(message, credential), null, statusCode);
    }

    public static string? TryGetSafeErrorCode(string? errorBody, string? credential)
    {
        if (string.IsNullOrWhiteSpace(errorBody))
            return null;

        try
        {
            using var doc = JsonDocument.Parse(errorBody);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            var candidate = root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object
                ? ReadString(error, "code") ?? ReadString(error, "type")
                : ReadString(root, "code");

            if (candidate is null || !SafeCode().IsMatch(candidate))
                return null;

            if (!string.IsNullOrEmpty(credential) &&
                (candidate.Contains(credential, StringComparison.Ordinal) || credential.Contains(candidate, StringComparison.Ordinal)))
            {
                return null;
            }

            return candidate;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string Scrub(string text, string? credential) =>
        string.IsNullOrEmpty(credential) ? text : text.Replace(credential, "[REDACTED]", StringComparison.Ordinal);

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex SafeCode();
}

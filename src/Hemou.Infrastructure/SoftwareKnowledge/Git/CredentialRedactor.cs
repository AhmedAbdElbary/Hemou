using System.Text.RegularExpressions;

namespace Hemou.Infrastructure.SoftwareKnowledge.Git;

public static partial class CredentialRedactor
{
    public static string Redact(string? input, string? secret = null)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var result = input;

        if (!string.IsNullOrEmpty(secret))
            result = result.Replace(secret, "[REDACTED]", StringComparison.Ordinal);

        result = UrlUserInfoRegex().Replace(result, "$1[REDACTED]@");
        result = AuthHeaderRegex().Replace(result, "$1[REDACTED]");
        return result;
    }

    [GeneratedRegex(@"(https?://)([^/@\s]+)@", RegexOptions.IgnoreCase)]
    private static partial Regex UrlUserInfoRegex();

    [GeneratedRegex(@"(Authorization:\s*(?:Bearer|Basic)\s+)([^\s\r\n]+)", RegexOptions.IgnoreCase)]
    private static partial Regex AuthHeaderRegex();
}

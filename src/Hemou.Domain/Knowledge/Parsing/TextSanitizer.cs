using System.Text;
using System.Text.RegularExpressions;

namespace Hemou.Domain.Knowledge.Parsing;

public static partial class TextSanitizer
{
    public static string Sanitize(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var preNormalized = input.Replace("\r\n", "\n", StringComparison.Ordinal);
        var sb = new StringBuilder(preNormalized.Length);
        foreach (var ch in preNormalized)
        {
            if (ch is '\0' or '\uFEFF' or '\u200B' or '\u200C' or '\u200D' or '\u2060')
                continue;

            if (ch == '\r')
            {
                sb.Append('\n');
                continue;
            }

            if (ch is '\n' or '\t')
            {
                sb.Append(ch);
                continue;
            }

            // Strip C0 (0x00-0x1F) and C1 (0x7F-0x9F) control characters
            if (ch < '\u0020' || (ch >= '\u007F' && ch <= '\u009F'))
                continue;

            sb.Append(ch);
        }

        // Normalize \r\n that turned into \n\n back to \n? Wait: handle \r\n before loop!
        var normalized = sb.ToString();
        normalized = normalized.Normalize(NormalizationForm.FormC);
        normalized = HorizontalWhitespaceRegex().Replace(normalized, " ");
        normalized = ExcessiveNewlinesRegex().Replace(normalized, "\n\n");
        return normalized.Trim();
    }

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex HorizontalWhitespaceRegex();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex ExcessiveNewlinesRegex();
}

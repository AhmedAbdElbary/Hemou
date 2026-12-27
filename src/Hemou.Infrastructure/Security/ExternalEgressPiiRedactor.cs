using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Hemou.Infrastructure.Security;

/// <summary>
/// Always-active redactor applied to text before it leaves the host for an external AI provider.
/// Built-in patterns (credentials, contact data, national identifiers, payment cards, IP addresses) are
/// applied regardless of audit settings; <c>Hemou:Audit:PiiPatterns</c> are applied in addition.
/// A regex timeout fails closed so unredacted text is never sent.
/// </summary>
public sealed class ExternalEgressPiiRedactor
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);
    private const RegexOptions Opts = RegexOptions.Compiled | RegexOptions.CultureInvariant;

    private static readonly Regex Jwt = new(@"\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}", Opts, RegexTimeout);
    private static readonly Regex BearerToken = new(@"(?i)\bbearer\s+[A-Za-z0-9._~+/=-]{8,}", Opts, RegexTimeout);
    private static readonly Regex ProviderApiKey = new(
        @"\b(?:sk-[A-Za-z0-9_-]{8,}|gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,}|xox[abprs]-[A-Za-z0-9-]{10,}|AKIA[0-9A-Z]{16})",
        Opts,
        RegexTimeout);
    private static readonly Regex SecretAssignment = new(
        @"(?i)\b(?<name>api[_-]?key|apikey|access[_-]?key|client[_-]?secret|secret|token|password|passwd|pwd)(?<sep>\s*[:=]\s*[""']?)[^\s""',;]{4,}",
        Opts,
        RegexTimeout);
    private static readonly Regex Email = new(@"\b[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\b", Opts, RegexTimeout);
    private static readonly Regex CardCandidate = new(@"(?<!\d)(?:\d[ -]?){12,18}\d(?!\d)", Opts, RegexTimeout);
    private static readonly Regex Ssn = new(@"(?<!\d)\d{3}-\d{2}-\d{4}(?!\d)", Opts, RegexTimeout);
    private static readonly Regex LabeledNationalId = new(
        @"(?i)\b(?<label>national[\s_-]*id(?:entity)?(?:\s*(?:no|number))?|passport(?:\s*(?:no|number))?|id\s*number)(?<sep>\s*[:#]?\s*)[A-Za-z0-9-]{5,20}",
        Opts,
        RegexTimeout);
    private static readonly Regex Phone = new(
        @"(?<![\w+])(?:\+\d{1,3}[\s.-]?(?:\(\d{1,4}\)[\s.-]?)?\d{1,4}(?:[\s.-]?\d{2,4}){2,4}|(?:\(\d{3}\)\s?|\d{3}[ .-])\d{3}[ .-]\d{4})(?!\w)",
        Opts,
        RegexTimeout);
    private static readonly Regex IPv4 = new(
        @"(?<![\d.])(?:(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)\.){3}(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(?![\d.])",
        Opts,
        RegexTimeout);
    private static readonly Regex IPv6Candidate = new(@"(?<![\w:])[0-9A-Fa-f]{0,4}(?::[0-9A-Fa-f]{0,4}){2,7}(?![\w:])", Opts, RegexTimeout);

    private readonly Regex[] _additionalPatterns;

    public ExternalEgressPiiRedactor(IEnumerable<string>? additionalPatterns = null)
    {
        _additionalPatterns = (additionalPatterns ?? [])
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => new Regex(p, Opts, RegexTimeout))
            .ToArray();
    }

    public string Redact(string input)
    {
        if (string.IsNullOrEmpty(input))
            return input;

        try
        {
            var result = Jwt.Replace(input, "[REDACTED:TOKEN]");
            result = BearerToken.Replace(result, "Bearer [REDACTED:TOKEN]");
            result = ProviderApiKey.Replace(result, "[REDACTED:API_KEY]");
            result = SecretAssignment.Replace(result, m => m.Groups["name"].Value + m.Groups["sep"].Value + "[REDACTED:SECRET]");
            result = Email.Replace(result, "[REDACTED:EMAIL]");
            result = CardCandidate.Replace(result, m => PassesLuhn(m.Value) ? "[REDACTED:CARD]" : m.Value);
            result = Ssn.Replace(result, "[REDACTED:NATIONAL_ID]");
            result = LabeledNationalId.Replace(result, m => m.Groups["label"].Value + m.Groups["sep"].Value + "[REDACTED:NATIONAL_ID]");
            result = IPv4.Replace(result, "[REDACTED:IP]");
            result = Phone.Replace(result, "[REDACTED:PHONE]");
            result = IPv6Candidate.Replace(result, m => IsIPv6(m.Value) ? "[REDACTED:IP]" : m.Value);

            foreach (var regex in _additionalPatterns)
                result = regex.Replace(result, "[REDACTED]");

            return result;
        }
        catch (RegexMatchTimeoutException ex)
        {
            throw new InvalidOperationException("PII redaction before external AI egress timed out; the external call was blocked.", ex);
        }
    }

    private static bool PassesLuhn(string candidate)
    {
        var digits = candidate.Where(char.IsAsciiDigit).Select(c => c - '0').ToArray();
        if (digits.Length is < 13 or > 19)
            return false;

        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var d = digits[digits.Length - 1 - i];
            if (i % 2 == 1)
            {
                d *= 2;
                if (d > 9)
                    d -= 9;
            }

            sum += d;
        }

        return sum % 10 == 0;
    }

    private static bool IsIPv6(string candidate) =>
        candidate.Any(Uri.IsHexDigit) &&
        IPAddress.TryParse(candidate, out var address) &&
        address.AddressFamily == AddressFamily.InterNetworkV6;
}

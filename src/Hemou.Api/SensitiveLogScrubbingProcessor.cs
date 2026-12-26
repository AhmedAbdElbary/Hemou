using System.Text.RegularExpressions;
using Hemou.Application.Audit.Contracts;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Hemou.Api;

public sealed partial class SensitiveLogScrubbingProcessor(IPiiRedactor? piiRedactor = null) : BaseProcessor<LogRecord>
{
    private const string RedactedValue = "[REDACTED]";

    public override void OnEnd(LogRecord data)
    {
        if (data is null)
            return;

        if (!string.IsNullOrEmpty(data.FormattedMessage))
            data.FormattedMessage = ScrubText(data.FormattedMessage);

        if (!string.IsNullOrEmpty(data.Body))
            data.Body = ScrubText(data.Body);

        if (data.Exception is not null)
        {
            var (changed, scrubbedEx) = ScrubExceptionRecursive(data.Exception);
            if (changed)
                data.Exception = scrubbedEx;
        }

        if (data.Attributes is not null)
        {
            var updated = new List<KeyValuePair<string, object?>>(data.Attributes.Count);
            var changed = false;
            foreach (var attr in data.Attributes)
            {
                if (SensitiveDataScrubbingProcessor.IsSensitiveKey(attr.Key))
                {
                    updated.Add(new KeyValuePair<string, object?>(attr.Key, RedactedValue));
                    changed = true;
                }
                else if (attr.Value is string str)
                {
                    var scrubbed = ScrubText(str);
                    if (!string.Equals(scrubbed, str, StringComparison.Ordinal))
                        changed = true;
                    updated.Add(new KeyValuePair<string, object?>(attr.Key, scrubbed));
                }
                else
                {
                    updated.Add(attr);
                }
            }

            if (changed)
                data.Attributes = updated;
        }
    }

    private (bool Changed, Exception Scrubbed) ScrubExceptionRecursive(Exception ex)
    {
        var scrubbedMsg = ScrubText(ex.Message);
        var msgChanged = !string.Equals(scrubbedMsg, ex.Message, StringComparison.Ordinal);

        if (ex is AggregateException agg)
        {
            var innerResults = agg.InnerExceptions.Select(ScrubExceptionRecursive).ToArray();
            var anyInnerChanged = innerResults.Any(r => r.Changed);
            if (!msgChanged && !anyInnerChanged)
                return (false, ex);

            return (true, new AggregateException(scrubbedMsg, innerResults.Select(r => r.Scrubbed)));
        }

        Exception? scrubbedInner = ex.InnerException;
        var innerChanged = false;
        if (ex.InnerException is not null)
        {
            var res = ScrubExceptionRecursive(ex.InnerException);
            innerChanged = res.Changed;
            scrubbedInner = res.Scrubbed;
        }

        if (!msgChanged && !innerChanged)
            return (false, ex);

        var formatted = msgChanged ? $"{ex.GetType().Name}: {scrubbedMsg}" : $"{ex.GetType().Name}: {ex.Message}";
        return (true, new InvalidOperationException(formatted, scrubbedInner));
    }

    private string ScrubText(string value)
    {
        var result = piiRedactor is null ? value : piiRedactor.RedactText(value);
        if (result.Contains("Bearer ", StringComparison.OrdinalIgnoreCase))
            result = BearerRegex().Replace(result, $"Bearer {RedactedValue}");
        if (JwtRegex().IsMatch(result))
            result = JwtRegex().Replace(result, RedactedValue);
        result = HeaderSecretRegex().Replace(result, $"$1: {RedactedValue}");
        result = QueryKeyRegex().Replace(result, $"$1$2={RedactedValue}");
        result = SkKeyRegex().Replace(result, RedactedValue);
        return result;
    }

    [GeneratedRegex(@"Bearer\s+\S+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}", RegexOptions.Compiled)]
    private static partial Regex JwtRegex();

    [GeneratedRegex(@"\b(Authorization|api-key|x-api-key|x-goog-api-key|Ocp-Apim-Subscription-Key)\s*:\s*[^\r\n]+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex HeaderSecretRegex();

    [GeneratedRegex(@"([?&])(key|api-key|api_key|code|sig)=[^&\s]+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex QueryKeyRegex();

    [GeneratedRegex(@"\bsk-[A-Za-z0-9_\-]{6,}", RegexOptions.Compiled)]
    private static partial Regex SkKeyRegex();
}

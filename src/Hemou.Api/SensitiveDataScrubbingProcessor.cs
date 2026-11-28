using System.Diagnostics;
using System.Text.RegularExpressions;
using OpenTelemetry;

namespace Hemou.Api;

public sealed partial class SensitiveDataScrubbingProcessor : BaseProcessor<Activity>
{
    private const string RedactedValue = "[REDACTED]";

    private static readonly string[] SensitiveTagSubstrings =
    [
        "authorization",
        "cookie",
        "set-cookie",
        "access_token",
        "refresh_token",
        "id_token",
        "bearer",
        "secret",
        "password",
        "api_key",
        "apikey"
    ];

    public override void OnEnd(Activity data)
    {
        if (data is null)
            return;

        foreach (var tag in data.TagObjects.ToArray())
        {
            if (IsSensitiveKey(tag.Key))
            {
                data.SetTag(tag.Key, RedactedValue);
                continue;
            }

            if (tag.Value is string strVal && ContainsJwtOrBearer(strVal))
            {
                data.SetTag(tag.Key, RedactedValue);
            }
        }
    }

    private static bool IsSensitiveKey(string key)
    {
        foreach (var sub in SensitiveTagSubstrings)
        {
            if (key.Contains(sub, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool ContainsJwtOrBearer(string value) =>
        value.Contains("Bearer ", StringComparison.OrdinalIgnoreCase) ||
        JwtRegex().IsMatch(value);

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}", RegexOptions.Compiled)]
    private static partial Regex JwtRegex();
}

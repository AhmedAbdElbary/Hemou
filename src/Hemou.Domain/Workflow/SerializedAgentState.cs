using System.Text.RegularExpressions;

namespace Hemou.Domain.Workflow;

public sealed partial record SerializedAgentState
{
    public static readonly SerializedAgentState Empty = new("{}");

    public SerializedAgentState(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new ArgumentException("Serialized agent state cannot be empty.", nameof(json));

        if (ContainsSensitiveTokenPattern(json))
            throw new InvalidOperationException("Serialized agent state must never contain bearer or refresh tokens.");

        Json = json;
    }

    public string Json { get; }

    private static bool ContainsSensitiveTokenPattern(string value)
    {
        if (value.Contains("access_token", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("refresh_token", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return JwtPattern().IsMatch(value);
    }

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{8,}\.eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}", RegexOptions.CultureInvariant)]
    private static partial Regex JwtPattern();
}

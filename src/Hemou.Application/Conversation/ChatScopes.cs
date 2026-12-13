namespace Hemou.Application.Conversation;

public static class ChatScopes
{
    public const string Auto = "auto";

    public static IReadOnlyList<string> Allowed { get; } = [Auto, "docs", "code", "api_specs"];

    public static bool IsAllowed(string? scope) =>
        scope is not null && Allowed.Contains(scope.Trim().ToLowerInvariant(), StringComparer.Ordinal);

    // Returns null for automatic routing; otherwise the manual profile override.
    public static IReadOnlyList<string>? ResolveOverride(IReadOnlyList<string>? scopes, string? legacyMode)
    {
        if (scopes is { Count: > 0 })
        {
            var normalized = scopes
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s.Trim().ToLowerInvariant())
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            return normalized.Length == 0 || normalized.Contains(Auto) ? null : normalized;
        }

        if (string.IsNullOrWhiteSpace(legacyMode))
            return null;

        return [legacyMode.Trim().ToLowerInvariant()];
    }
}

namespace Hemou.Infrastructure.Retrieval;

public sealed class QueryRouterOptions
{
    public const string SectionName = "Hemou:Retrieval:Router";

    public static IReadOnlyList<string> SupportedProfiles { get; } = ["docs", "code", "api_specs"];

    public bool EnableLlmClassification { get; set; }

    public int LlmTimeoutSeconds { get; set; } = 2;

    public int MaxConcurrentBranches { get; set; } = 3;

    public int PerProfileCandidateLimit { get; set; } = 40;

    // Left empty by default because the configuration binder appends to (rather than replaces) initialized collections.
    public string[] DefaultProfiles { get; set; } = [];

    public IReadOnlyList<string> EffectiveDefaultProfiles =>
        DefaultProfiles.Length == 0
            ? SupportedProfiles
            : DefaultProfiles
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim().ToLowerInvariant())
                .Distinct(StringComparer.Ordinal)
                .ToArray();
}

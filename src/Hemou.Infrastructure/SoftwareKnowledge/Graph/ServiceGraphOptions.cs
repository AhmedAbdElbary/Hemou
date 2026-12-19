namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

public sealed class ServiceGraphOptions
{
    public const string SectionName = "Hemou:CodeKnowledge:Graph";

    /// <summary>Organization segment of service keys (<c>service:{org}/{app}</c>).</summary>
    public string Organization { get; set; } = "local";

    /// <summary>Alias (repository, compose service, host or <c>x-service</c> name) to canonical application name.</summary>
    public Dictionary<string, string> ServiceAliases { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public int MaxSourceFileBytes { get; set; } = 1_048_576;

    public int MaxFilesPerSlice { get; set; } = 5_000;

    public int MaxEdgesPerSlice { get; set; } = 20_000;

    /// <summary>Server-side maximum traversal depth for graph reads.</summary>
    public int MaxTraversalDepth { get; set; } = 4;

    public int MaxExpandedNodes { get; set; } = 200;

    public int MaxExpandedEdges { get; set; } = 500;

    /// <summary>Per-traversal statement timeout; an exceeded timeout returns a truncated result.</summary>
    public int QueryTimeoutSeconds { get; set; } = 2;
}
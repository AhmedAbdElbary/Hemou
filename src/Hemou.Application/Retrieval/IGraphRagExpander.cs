namespace Hemou.Application.Retrieval;

/// <summary>Expands an impact question into authorized service-graph evidence (GraphRAG).</summary>
public interface IGraphRagExpander
{
    bool Enabled { get; }

    /// <summary>
    /// Returns null when no single seed node can be resolved (none or ambiguous) so the caller falls back to plain
    /// hybrid search.
    /// </summary>
    Task<GraphRagExpansion?> ExpandAsync(
        string query,
        IReadOnlyCollection<string> principals,
        CancellationToken cancellationToken = default);
}

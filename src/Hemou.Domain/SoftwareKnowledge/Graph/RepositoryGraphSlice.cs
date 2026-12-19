namespace Hemou.Domain.SoftwareKnowledge.Graph;

/// <summary>
/// The complete graph contribution of one repository at one commit: the unit that is atomically replaced on
/// re-sync. Invariants: one assertion per canonical key, one edge per (from, to, kind, protocol), no self loops,
/// and every edge endpoint has an assertion in the slice.
/// </summary>
public sealed class RepositoryGraphSlice
{
    private RepositoryGraphSlice(
        RepoId repositoryId,
        CommitSha commitSha,
        IReadOnlyList<NodeAssertion> assertions,
        IReadOnlyList<GraphEdge> edges,
        bool isTruncated)
    {
        RepositoryId = repositoryId;
        CommitSha = commitSha;
        Assertions = assertions;
        Edges = edges;
        IsTruncated = isTruncated;
    }

    public RepoId RepositoryId { get; }
    public CommitSha CommitSha { get; }
    public IReadOnlyList<NodeAssertion> Assertions { get; }
    public IReadOnlyList<GraphEdge> Edges { get; }
    public bool IsTruncated { get; }

    /// <summary>
    /// Builds a normalized slice: assertions are deduplicated per key (declared &gt; inferred &gt; unresolved, then
    /// highest confidence), edges per (from, to, kind, protocol) keeping the highest confidence, self loops are
    /// dropped, and edge endpoints without an assertion receive an inferred (or unresolved) one.
    /// </summary>
    public static RepositoryGraphSlice Create(
        RepoId repositoryId,
        CommitSha commitSha,
        IEnumerable<NodeAssertion> assertions,
        IEnumerable<GraphEdge> edges)
    {
        ArgumentNullException.ThrowIfNull(commitSha);
        ArgumentNullException.ThrowIfNull(assertions);
        ArgumentNullException.ThrowIfNull(edges);

        var dedupedEdges = edges
            .Where(e => !e.IsSelfLoop)
            .GroupBy(e => (e.From, e.To, e.Kind, e.Protocol))
            .Select(g => g.OrderByDescending(e => e.Confidence)
                .ThenByDescending(e => GraphConfidence.Rank(e.Provenance))
                .ThenBy(e => e.Evidence.Path.Value, StringComparer.Ordinal)
                .ThenBy(e => e.Evidence.Lines.StartLine)
                .First())
            .OrderBy(e => e.From.Value, StringComparer.Ordinal)
            .ThenBy(e => e.To.Value, StringComparer.Ordinal)
            .ThenBy(e => e.Kind)
            .ThenBy(e => e.Protocol)
            .ToArray();

        var byKey = new Dictionary<CanonicalNodeKey, NodeAssertion>();
        foreach (var assertion in assertions)
        {
            if (!byKey.TryGetValue(assertion.Key, out var current) || IsStronger(assertion, current))
                byKey[assertion.Key] = assertion;
        }

        foreach (var edge in dedupedEdges)
        {
            foreach (var key in new[] { edge.From, edge.To })
            {
                if (!byKey.ContainsKey(key))
                {
                    byKey[key] = new NodeAssertion(
                        key,
                        key.DefaultDisplayName,
                        key.IsUnresolved ? GraphProvenance.Unresolved : GraphProvenance.Inferred,
                        edge.Confidence,
                        edge.Evidence);
                }
            }
        }

        var orderedAssertions = byKey.Values.OrderBy(a => a.Key.Value, StringComparer.Ordinal).ToArray();
        return new RepositoryGraphSlice(repositoryId, commitSha, orderedAssertions, dedupedEdges, isTruncated: false);
    }

    /// <summary>
    /// Keeps at most <paramref name="maxEdges"/> edges, preferring declared then higher-confidence edges. Assertions
    /// are retained unchanged. Returns this instance when already within bounds.
    /// </summary>
    public RepositoryGraphSlice LimitEdges(int maxEdges)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxEdges);
        if (Edges.Count <= maxEdges)
            return this;

        var kept = Edges
            .OrderByDescending(e => GraphConfidence.Rank(e.Provenance))
            .ThenByDescending(e => e.Confidence)
            .ThenBy(e => e.From.Value, StringComparer.Ordinal)
            .ThenBy(e => e.To.Value, StringComparer.Ordinal)
            .ThenBy(e => e.Kind)
            .ThenBy(e => e.Protocol)
            .Take(maxEdges)
            .ToArray();

        return new RepositoryGraphSlice(
            RepositoryId,
            CommitSha,
            Assertions,
            kept.OrderBy(e => e.From.Value, StringComparer.Ordinal)
                .ThenBy(e => e.To.Value, StringComparer.Ordinal)
                .ThenBy(e => e.Kind)
                .ThenBy(e => e.Protocol)
                .ToArray(),
            isTruncated: true);
    }

    private static bool IsStronger(NodeAssertion candidate, NodeAssertion current)
    {
        var rank = GraphConfidence.Rank(candidate.Provenance).CompareTo(GraphConfidence.Rank(current.Provenance));
        return rank != 0 ? rank > 0 : candidate.Confidence > current.Confidence;
    }
}
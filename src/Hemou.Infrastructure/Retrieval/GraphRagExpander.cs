using System.Globalization;
using System.Text.RegularExpressions;
using Hemou.Application.Retrieval;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Retrieval;

/// <summary>
/// GraphRAG expansion that resolves a single seed node from an impact question and turns the authorized,
/// bounded traversal around it into code-locator evidence hits. It only talks to the service graph through
/// <see cref="IServiceGraphReadService"/>, which enforces per-hop ACLs.
/// </summary>
public sealed partial class GraphRagExpander(
    IOptions<GraphRagOptions> options,
    IServiceGraphReadService? readService = null) : IGraphRagExpander
{
    private const int SearchLimit = 10;
    private const string ServiceKind = "Service";

    public bool Enabled => options.Value.Enabled && readService is not null;

    public async Task<GraphRagExpansion?> ExpandAsync(
        string query,
        IReadOnlyCollection<string> principals,
        CancellationToken cancellationToken = default)
    {
        if (!Enabled || string.IsNullOrWhiteSpace(query) || principals.Count == 0)
            return null;

        var settings = options.Value;
        GraphNodeSummaryDto? seed = null;
        foreach (var term in ExtractSeedTerms(query).Take(settings.MaxSeeds))
        {
            var matches = await readService!.SearchNodesAsync(term, principals, SearchLimit, cancellationToken);
            if (matches.Count == 0)
                continue;

            seed = ResolveSeed(term, matches);
            if (seed is null)
                return null;

            break;
        }

        if (seed is null)
            return null;

        var direction = BothDirectionsRegex().IsMatch(query)
            ? GraphTraversalDirection.Both
            : GraphTraversalDirection.Upstream;
        var impact = await readService!.GetImpactAsync(
            new GraphImpactQuery(seed.Id, direction, settings.DefaultMaxDepth),
            principals,
            cancellationToken);
        if (impact is null)
            return null;

        var names = impact.Nodes.ToDictionary(n => n.Id, n => n.DisplayName);
        var affected = impact.Nodes
            .Where(n => n.Id != impact.Start.Id && string.Equals(n.Kind, ServiceKind, StringComparison.Ordinal))
            .OrderBy(n => n.Hop)
            .ThenBy(n => n.DisplayName, StringComparer.OrdinalIgnoreCase)
            .Select(n => n.DisplayName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var hits = impact.Edges
            .Take(settings.MaxExpandedChunks)
            .Select(e => ToEvidenceHit(e, names))
            .ToArray();

        return new GraphRagExpansion(impact.Start.Id, impact.Start.DisplayName, affected, impact.Truncated, hits);
    }

    /// <summary>Candidate seed terms in priority order: backtick terms, dotted names, PascalCase identifiers, kebab names.</summary>
    public static IReadOnlyList<string> ExtractSeedTerms(string query)
    {
        var terms = new List<string>();
        foreach (var regex in new[] { BacktickRegex(), DottedRegex(), PascalCaseRegex(), KebabRegex() })
        {
            foreach (Match match in regex.Matches(query))
            {
                var value = (match.Groups["term"].Success ? match.Groups["term"].Value : match.Value).Trim();
                if (value.Length > 1 && !terms.Contains(value, StringComparer.OrdinalIgnoreCase))
                    terms.Add(value);
            }
        }

        return terms;
    }

    private static GraphNodeSummaryDto? ResolveSeed(string term, IReadOnlyList<GraphNodeSummaryDto> matches)
    {
        var exact = matches
            .Where(m => IsExactMatch(term, m))
            .DistinctBy(m => m.Id)
            .ToArray();
        if (exact.Length == 1)
            return exact[0];
        if (exact.Length > 1)
            return null;

        var distinct = matches.DistinctBy(m => m.Id).ToArray();
        return distinct.Length == 1 ? distinct[0] : null;
    }

    private static bool IsExactMatch(string term, GraphNodeSummaryDto node) =>
        string.Equals(node.DisplayName, term, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(node.CanonicalKey, term, StringComparison.OrdinalIgnoreCase) ||
        node.CanonicalKey.EndsWith("/" + term, StringComparison.OrdinalIgnoreCase) ||
        node.CanonicalKey.EndsWith("#" + term, StringComparison.OrdinalIgnoreCase);

    private static HybridSearchHitDto ToEvidenceHit(GraphEdgeDto edge, IReadOnlyDictionary<Guid, string> names)
    {
        var from = names.GetValueOrDefault(edge.FromNodeId, edge.FromNodeId.ToString());
        var to = names.GetValueOrDefault(edge.ToNodeId, edge.ToNodeId.ToString());
        var evidence = edge.Evidence;
        var content = string.Create(
            CultureInfo.InvariantCulture,
            $"{from} {edge.Kind} {to} ({edge.Provenance}, confidence {edge.Confidence:0.00})");

        return new HybridSearchHitDto(
            ChunkId: edge.Id,
            DocumentId: edge.Id,
            Ordinal: 0,
            Content: content,
            Locator: new ChunkLocatorDto(StartLine: evidence.StartLine, EndLine: evidence.EndLine),
            Title: $"{evidence.Repository}/{evidence.Path}",
            DocumentType: "code",
            RevisionLabel: evidence.CommitSha,
            IsCurrentRevision: true,
            Source: GraphImpactSummaryDto.EvidenceSource,
            VectorScore: null,
            FtsScore: null,
            RrfScore: 0,
            RerankerScore: null,
            CodeLocator: new CodeChunkLocatorDto(
                evidence.Repository,
                evidence.Path,
                evidence.CommitSha,
                evidence.StartLine,
                evidence.EndLine,
                SymbolName: null),
            IndexProfile: "code");
    }

    [GeneratedRegex(@"`(?<term>[^`\r\n]{2,200})`", RegexOptions.CultureInvariant)]
    private static partial Regex BacktickRegex();

    [GeneratedRegex(@"\b[A-Za-z][A-Za-z0-9_-]*(?:\.[A-Za-z0-9_-]+)+\b", RegexOptions.CultureInvariant)]
    private static partial Regex DottedRegex();

    [GeneratedRegex(@"\b[A-Z][a-z0-9]+(?:[A-Z][a-z0-9]*)+\b", RegexOptions.CultureInvariant)]
    private static partial Regex PascalCaseRegex();

    [GeneratedRegex(@"\b[a-z][a-z0-9]*(?:-[a-z0-9]+)+\b", RegexOptions.CultureInvariant)]
    private static partial Regex KebabRegex();

    [GeneratedRegex(@"\b(depends\s+on|downstream)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BothDirectionsRegex();
}

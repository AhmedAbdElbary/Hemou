using System.Data.Common;
using Dapper;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

/// <summary>
/// Bounded, per-hop ACL-checked traversal of the service graph. An edge is followed only when the edge ACL, the
/// edge repository's live ACL and at least one authorized assertion of the next node (assertion ACL plus that
/// assertion repository's live ACL) all admit the caller, so nothing behind a hidden node is ever reached.
/// </summary>
public sealed class PostgresServiceGraphReadService(
    IDbConnectionFactory connectionFactory,
    ICodeSnapshotReadStore snapshotReadStore,
    IOptions<ServiceGraphOptions> options,
    ILogger<PostgresServiceGraphReadService> logger) : IServiceGraphReadService
{
    public const string TruncatedByDepth = "depth";
    public const string TruncatedByNodes = "nodes";
    public const string TruncatedByEdges = "edges";
    public const string TruncatedByTimeout = "timeout";

    private const int MaxSearchLimit = 50;
    private const int SnippetContextLines = 3;
    private const int MaxSnippetChars = 4096;

    private const string NodeVisibleSql = """
        EXISTS (
            SELECT 1
            FROM software_knowledge.node_assertions va
            JOIN software_knowledge.code_repositories vr ON vr.id = va.repository_id
            WHERE va.node_id = {0}
              AND va.allowed_principals && @Principals
              AND vr.allowed_principals && @Principals)
        """;

    private const string EdgeRepositoryVisibleSql = """
        EXISTS (
            SELECT 1
            FROM software_knowledge.code_repositories er
            WHERE er.id = e.repository_id
              AND er.allowed_principals && @Principals)
        """;

    private const string BestAssertionSql = """
        SELECT DISTINCT ON (n.id)
            n.id AS Id,
            n.canonical_key AS CanonicalKey,
            n.node_kind AS Kind,
            a.display_name AS DisplayName,
            a.provenance AS Provenance,
            a.confidence AS Confidence
        FROM software_knowledge.service_nodes n
        JOIN software_knowledge.node_assertions a ON a.node_id = n.id
        JOIN software_knowledge.code_repositories ar ON ar.id = a.repository_id
        WHERE n.id = ANY(@Ids)
          AND a.allowed_principals && @Principals
          AND ar.allowed_principals && @Principals
        ORDER BY n.id,
                 CASE a.provenance WHEN 'declared' THEN 0 WHEN 'inferred' THEN 1 ELSE 2 END,
                 a.confidence DESC,
                 a.display_name,
                 a.id;
        """;

    private const string EdgeDetailsSql = """
        SELECT
            e.id AS Id,
            e.from_node_id AS FromNodeId,
            e.to_node_id AS ToNodeId,
            e.edge_kind AS Kind,
            e.protocol AS Protocol,
            e.provenance AS Provenance,
            e.confidence AS Confidence,
            r.name AS Repository,
            e.evidence_file_path AS Path,
            e.commit_sha AS CommitSha,
            e.evidence_start_line AS StartLine,
            e.evidence_end_line AS EndLine
        FROM software_knowledge.graph_edges e
        JOIN software_knowledge.code_repositories r ON r.id = e.repository_id
        WHERE e.id = ANY(@Ids)
          AND e.allowed_principals && @Principals
          AND r.allowed_principals && @Principals;
        """;

    // Evidence access (and citation re-verification): edge ACL, live edge-repository ACL and an authorized
    // assertion on both endpoint nodes.
    private static readonly string AuthorizedEdgeDetailsSql = EdgeDetailsSql.TrimEnd().TrimEnd(';') + $"""

          AND {string.Format(System.Globalization.CultureInfo.InvariantCulture, NodeVisibleSql, "e.from_node_id")}
          AND {string.Format(System.Globalization.CultureInfo.InvariantCulture, NodeVisibleSql, "e.to_node_id")};
        """;

    public GraphLimitsDto GetLimits()
    {
        var value = options.Value;
        return new GraphLimitsDto(value.MaxTraversalDepth, value.MaxExpandedNodes, value.MaxExpandedEdges);
    }

    public async Task<IReadOnlyList<GraphNodeSummaryDto>> SearchNodesAsync(
        string term,
        IReadOnlyCollection<string> principals,
        int limit,
        CancellationToken cancellationToken = default)
    {
        if (principals.Count == 0 || string.IsNullOrWhiteSpace(term))
            return [];

        var normalized = term.Trim().ToLowerInvariant();
        var escaped = EscapeLike(normalized);

        // Matching only considers authorized assertions, so hidden names/aliases cannot be probed by search.
        const string sql = """
            WITH matches AS (
                SELECT a.node_id,
                       min(CASE
                           WHEN lower(n.canonical_key) = @Term OR lower(a.display_name) = @Term
                                OR EXISTS (SELECT 1 FROM unnest(a.aliases) al WHERE lower(al) = @Term) THEN 0
                           WHEN lower(a.display_name) LIKE @Prefix ESCAPE '\'
                                OR EXISTS (SELECT 1 FROM unnest(a.aliases) al WHERE lower(al) LIKE @Prefix ESCAPE '\') THEN 1
                           ELSE 2
                       END) AS match_rank
                FROM software_knowledge.node_assertions a
                JOIN software_knowledge.service_nodes n ON n.id = a.node_id
                JOIN software_knowledge.code_repositories ar ON ar.id = a.repository_id
                WHERE a.allowed_principals && @Principals
                  AND ar.allowed_principals && @Principals
                  AND (lower(n.canonical_key) LIKE @Contains ESCAPE '\'
                       OR lower(a.display_name) LIKE @Contains ESCAPE '\'
                       OR EXISTS (SELECT 1 FROM unnest(a.aliases) al WHERE lower(al) LIKE @Contains ESCAPE '\'))
                GROUP BY a.node_id
            )
            SELECT m.node_id
            FROM matches m
            JOIN software_knowledge.service_nodes n ON n.id = m.node_id
            ORDER BY m.match_rank, length(n.canonical_key), n.canonical_key
            LIMIT @Limit;
            """;

        var param = new
        {
            Term = normalized,
            Prefix = escaped + "%",
            Contains = "%" + escaped + "%",
            Principals = principals.ToArray(),
            Limit = Math.Clamp(limit, 1, MaxSearchLimit)
        };

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        var ids = (await conn.QueryAsync<Guid>(new CommandDefinition(sql, param, cancellationToken: cancellationToken))).ToArray();
        if (ids.Length == 0)
            return [];

        var nodes = (await LoadNodesAsync(conn, null, ids, param.Principals, cancellationToken))
            .ToDictionary(n => n.Id);

        return ids
            .Where(nodes.ContainsKey)
            .Select(id => nodes[id])
            .Select(n => new GraphNodeSummaryDto(n.Id, n.CanonicalKey, n.Kind, n.DisplayName, n.Provenance, n.Confidence))
            .ToArray();
    }

    public async Task<GraphImpactResultDto?> GetImpactAsync(
        GraphImpactQuery query,
        IReadOnlyCollection<string> principals,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (principals.Count == 0)
            return null;

        var limits = options.Value;
        var principalArray = principals.ToArray();
        var appliedDepth = Math.Clamp(query.Depth, 1, Math.Max(1, limits.MaxTraversalDepth));
        var direction = query.Direction.ToString().ToLowerInvariant();

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        var startRow = (await LoadNodesAsync(conn, null, [query.StartNodeId], principalArray, cancellationToken)).SingleOrDefault();
        if (startRow is null)
            return null;

        var start = ToNode(startRow, 0);

        GraphImpactResultDto Result(IReadOnlyList<GraphNodeDto> nodes, IReadOnlyList<GraphEdgeDto> edges, string? reason) =>
            new(start, direction, query.Depth, appliedDepth, limits.MaxTraversalDepth, nodes, edges, reason is not null, reason);

        try
        {
            await using var tx = await conn.BeginTransactionAsync(cancellationToken);
            await conn.ExecuteAsync(new CommandDefinition(
                "SELECT set_config('statement_timeout', @Timeout, true);",
                new { Timeout = (limits.QueryTimeoutSeconds * 1000).ToString(System.Globalization.CultureInfo.InvariantCulture) },
                tx,
                cancellationToken: cancellationToken));

            var walks = new List<ServiceGraphWalkRow>();
            var edgeLimitHit = false;
            foreach (var (current, next) in DirectionColumns(query.Direction))
            {
                var rows = (await conn.QueryAsync<ServiceGraphWalkRow>(new CommandDefinition(
                    BuildWalkSql(current, next),
                    new { StartId = query.StartNodeId, Principals = principalArray, Depth = appliedDepth, EdgeLimit = limits.MaxExpandedEdges + 1 },
                    tx,
                    cancellationToken: cancellationToken))).ToArray();

                edgeLimitHit |= rows.Length > limits.MaxExpandedEdges;
                walks.AddRange(rows);
            }

            // Both directions may reach the same edge/node; keep the lowest hop for each.
            var edgeHops = walks
                .GroupBy(w => w.EdgeId)
                .Select(g => (EdgeId: g.Key, Hop: g.Min(w => w.Hop)))
                .OrderBy(e => e.Hop)
                .ThenBy(e => e.EdgeId)
                .ToList();
            if (edgeHops.Count > limits.MaxExpandedEdges)
            {
                edgeLimitHit = true;
                edgeHops = edgeHops.Take(limits.MaxExpandedEdges).ToList();
            }

            var keptEdgeIds = edgeHops.Select(e => e.EdgeId).ToHashSet();
            var nodeHops = new Dictionary<Guid, int> { [query.StartNodeId] = 0 };
            foreach (var walk in walks.Where(w => keptEdgeIds.Contains(w.EdgeId)))
            {
                if (!nodeHops.TryGetValue(walk.NodeId, out var hop) || walk.Hop < hop)
                    nodeHops[walk.NodeId] = walk.Hop;
            }

            var nodeLimitHit = nodeHops.Count > limits.MaxExpandedNodes;
            var keptNodeHops = nodeHops
                .OrderBy(n => n.Value)
                .ThenBy(n => n.Key != query.StartNodeId)
                .ThenBy(n => n.Key)
                .Take(Math.Max(1, limits.MaxExpandedNodes))
                .ToDictionary(n => n.Key, n => n.Value);

            var nodeRows = await LoadNodesAsync(conn, tx, keptNodeHops.Keys.ToArray(), principalArray, cancellationToken);
            var nodes = nodeRows
                .Select(r => ToNode(r, keptNodeHops[r.Id]))
                .OrderBy(n => n.Hop)
                .ThenBy(n => n.CanonicalKey, StringComparer.Ordinal)
                .ToArray();
            var visibleNodeIds = nodes.Select(n => n.Id).ToHashSet();

            var edgeOrder = edgeHops.Select((e, i) => (e.EdgeId, i)).ToDictionary(x => x.EdgeId, x => x.i);
            var edgeRows = keptEdgeIds.Count == 0
                ? []
                : await conn.QueryAsync<ServiceGraphEdgeRow>(new CommandDefinition(
                    EdgeDetailsSql,
                    new { Ids = keptEdgeIds.ToArray(), Principals = principalArray },
                    tx,
                    cancellationToken: cancellationToken));
            var edges = edgeRows
                .Where(e => visibleNodeIds.Contains(e.FromNodeId) && visibleNodeIds.Contains(e.ToNodeId))
                .OrderBy(e => edgeOrder[e.Id])
                .Select(ToEdge)
                .ToArray();

            string? reason = edgeLimitHit ? TruncatedByEdges : nodeLimitHit ? TruncatedByNodes : null;
            if (reason is null && await HasUnexpandedFrontierAsync(conn, tx, query.Direction, keptNodeHops, appliedDepth, principalArray, cancellationToken))
                reason = TruncatedByDepth;

            await tx.CommitAsync(cancellationToken);
            return Result(nodes, edges, reason);
        }
        catch (Exception ex) when (IsTraversalTimeout(ex) && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                "Service graph traversal exceeded {TimeoutSeconds} s (direction {Direction}, depth {Depth}); returning a truncated result.",
                limits.QueryTimeoutSeconds,
                direction,
                appliedDepth);
            return Result([start], [], TruncatedByTimeout);
        }
    }

    public async Task<GraphEdgeEvidenceDto?> GetEdgeEvidenceAsync(
        Guid edgeId,
        IReadOnlyCollection<string> principals,
        CancellationToken cancellationToken = default)
    {
        if (principals.Count == 0)
            return null;

        var principalArray = principals.ToArray();

        ServiceGraphEdgeRow? row;
        await using (var conn = await connectionFactory.OpenConnectionAsync(cancellationToken))
        {
            row = await conn.QuerySingleOrDefaultAsync<ServiceGraphEdgeRow>(new CommandDefinition(
                AuthorizedEdgeDetailsSql,
                new { Ids = new[] { edgeId }, Principals = principalArray },
                cancellationToken: cancellationToken));
        }

        if (row is null)
            return null;

        var source = await snapshotReadStore.GetSourceAsync(
            new GetCodeSnapshotSourceQuery(row.Repository, row.CommitSha, row.Path, principalArray),
            cancellationToken);

        return source is null
            ? new GraphEdgeEvidenceDto(ToEdge(row), Snippet: null, Stale: true)
            : new GraphEdgeEvidenceDto(ToEdge(row), BuildSnippet(source.Lines, row.StartLine, row.EndLine), Stale: false);
    }

    public async Task<IReadOnlySet<Guid>> FilterAuthorizedEdgeIdsAsync(
        IReadOnlyCollection<Guid> edgeIds,
        IReadOnlyCollection<string> principals,
        CancellationToken cancellationToken = default)
    {
        if (edgeIds.Count == 0 || principals.Count == 0)
            return new HashSet<Guid>();

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        var rows = await conn.QueryAsync<ServiceGraphEdgeRow>(new CommandDefinition(
            AuthorizedEdgeDetailsSql,
            new { Ids = edgeIds.Distinct().ToArray(), Principals = principals.ToArray() },
            cancellationToken: cancellationToken));

        return rows.Select(r => r.Id).ToHashSet();
    }

    /// <summary>True when <paramref name="exception"/> is PostgreSQL's statement_timeout cancellation (SQLSTATE 57014).</summary>
    public static bool IsTraversalTimeout(Exception exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.QueryCanceled } ||
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.QueryCanceled };

    private static async Task<bool> HasUnexpandedFrontierAsync(
        DbConnection conn,
        DbTransaction tx,
        GraphTraversalDirection direction,
        IReadOnlyDictionary<Guid, int> nodeHops,
        int appliedDepth,
        string[] principals,
        CancellationToken cancellationToken)
    {
        var frontier = nodeHops.Where(n => n.Value == appliedDepth).Select(n => n.Key).ToArray();
        if (frontier.Length == 0)
            return false;

        foreach (var (current, next) in DirectionColumns(direction))
        {
            var sql = $"""
                SELECT EXISTS (
                    SELECT 1
                    FROM software_knowledge.graph_edges e
                    WHERE e.{current} = ANY(@Frontier)
                      AND NOT (e.{next} = ANY(@Known))
                      AND {EdgeVisibleSql(next)});
                """;
            var exists = await conn.ExecuteScalarAsync<bool>(new CommandDefinition(
                sql,
                new { Frontier = frontier, Known = nodeHops.Keys.ToArray(), Principals = principals },
                tx,
                cancellationToken: cancellationToken));
            if (exists)
                return true;
        }

        return false;
    }

    private static async Task<IReadOnlyList<ServiceGraphNodeRow>> LoadNodesAsync(
        DbConnection conn,
        DbTransaction? tx,
        Guid[] ids,
        string[] principals,
        CancellationToken cancellationToken)
    {
        if (ids.Length == 0)
            return [];

        return (await conn.QueryAsync<ServiceGraphNodeRow>(new CommandDefinition(
            BestAssertionSql,
            new { Ids = ids, Principals = principals },
            tx,
            cancellationToken: cancellationToken))).ToArray();
    }

    private static IEnumerable<(string Current, string Next)> DirectionColumns(GraphTraversalDirection direction)
    {
        // Edges read "from depends on to": downstream follows from -> to, upstream (impact) follows to -> from.
        if (direction is GraphTraversalDirection.Upstream or GraphTraversalDirection.Both)
            yield return ("to_node_id", "from_node_id");
        if (direction is GraphTraversalDirection.Downstream or GraphTraversalDirection.Both)
            yield return ("from_node_id", "to_node_id");
    }

    private static string NodeVisible(string nodeColumn) =>
        string.Format(System.Globalization.CultureInfo.InvariantCulture, NodeVisibleSql, nodeColumn);

    private static string EdgeVisibleSql(string nextColumn) =>
        $"""
        e.allowed_principals && @Principals
        AND {EdgeRepositoryVisibleSql}
        AND {NodeVisible("e." + nextColumn)}
        """;

    private static string BuildWalkSql(string current, string next) =>
        $"""
        WITH RECURSIVE walk(edge_id, node_id, hop, path, closes_cycle) AS (
            SELECT e.id, e.{next}, 1, ARRAY[e.{current}, e.{next}], false
            FROM software_knowledge.graph_edges e
            WHERE e.{current} = @StartId
              AND {EdgeVisibleSql(next)}
            UNION ALL
            SELECT e.id, e.{next}, w.hop + 1, w.path || e.{next}, e.{next} = ANY(w.path)
            FROM walk w
            JOIN software_knowledge.graph_edges e ON e.{current} = w.node_id
            WHERE w.hop < @Depth
              AND NOT w.closes_cycle
              AND {EdgeVisibleSql(next)}
        )
        SELECT edge_id AS EdgeId, node_id AS NodeId, min(hop) AS Hop
        FROM walk
        GROUP BY edge_id, node_id
        ORDER BY min(hop), edge_id
        LIMIT @EdgeLimit;
        """;

    private static GraphNodeDto ToNode(ServiceGraphNodeRow row, int hop) =>
        new(row.Id, row.CanonicalKey, row.Kind, row.DisplayName, row.Provenance, row.Confidence, hop);

    private static GraphEdgeDto ToEdge(ServiceGraphEdgeRow row) =>
        new(
            row.Id,
            row.FromNodeId,
            row.ToNodeId,
            row.Kind,
            row.Protocol,
            row.Provenance,
            row.Confidence,
            new GraphEvidenceLocatorDto(row.Repository, row.Path, row.CommitSha, row.StartLine, row.EndLine));

    private static string BuildSnippet(IReadOnlyList<string> lines, int startLine, int endLine)
    {
        if (lines.Count == 0)
            return string.Empty;

        var first = Math.Clamp(startLine - SnippetContextLines, 1, lines.Count);
        var last = Math.Clamp(Math.Max(endLine, startLine) + SnippetContextLines, first, lines.Count);
        var snippet = string.Join('\n', lines.Skip(first - 1).Take(last - first + 1));
        return snippet.Length <= MaxSnippetChars ? snippet : snippet[..MaxSnippetChars];
    }

    private static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);
}

using System.Text.Json;
using Dapper;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge.Graph;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.SoftwareKnowledge.Graph;

/// <summary>
/// Persists repository graph slices inside the caller's unit-of-work transaction. Writes for one repository are
/// serialized by a transaction-scoped advisory lock; a write whose ACL version is older than the stored slice (or not
/// newer than a removal tombstone) is skipped. Replacement deletes and re-inserts only the slice repository's
/// assertions and edges, so facts contributed by other repositories to shared canonical nodes are untouched.
/// Canonical <c>service_nodes</c> are shared and never garbage-collected here: a node left without assertions is
/// invisible to every caller because visibility is derived from authorized assertions/edges only.
/// Assertion/edge <c>commit_sha</c> is the evidence file's commit (the slice commit when no evidence exists).
/// </summary>
public sealed class DapperServiceGraphRepository(
    IDbSession dbSession,
    IOptions<ServiceGraphOptions> options,
    ILogger<DapperServiceGraphRepository> logger) : IServiceGraphRepository
{
    public async Task<GraphSliceWriteStatus> ReplaceSliceAsync(
        RepositoryGraphSlice slice,
        IReadOnlyCollection<string> allowedPrincipals,
        long aclVersion,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(slice);
        ArgumentNullException.ThrowIfNull(allowedPrincipals);
        if (allowedPrincipals.Count == 0)
            throw new ArgumentException("A graph slice requires at least one allowed principal.", nameof(allowedPrincipals));

        var (connection, transaction) = RequireTransaction();
        var repositoryId = slice.RepositoryId.Value;
        if (!await TryLockFreshAsync(connection, transaction, repositoryId, aclVersion, cancellationToken))
            return GraphSliceWriteStatus.SkippedStale;

        var limited = slice.LimitEdges(options.Value.MaxEdgesPerSlice);
        if (limited.IsTruncated)
        {
            logger.LogWarning(
                "Graph slice for repository {RepositoryId} truncated from {EdgeCount} to {MaxEdges} edges.",
                repositoryId,
                slice.Edges.Count,
                options.Value.MaxEdgesPerSlice);
        }

        await DeleteRepositoryRowsAsync(connection, transaction, repositoryId, cancellationToken);
        var nodeIds = await UpsertNodesAsync(connection, transaction, limited, cancellationToken);
        var principals = allowedPrincipals.Order(StringComparer.Ordinal).ToArray();
        var now = DateTimeOffset.UtcNow;
        await InsertAssertionsAsync(connection, transaction, limited, nodeIds, principals, aclVersion, now, cancellationToken);
        await InsertEdgesAsync(connection, transaction, limited, nodeIds, principals, aclVersion, now, cancellationToken);
        await UpsertSliceAsync(
            connection,
            transaction,
            repositoryId,
            limited.CommitSha.Value,
            aclVersion,
            isDeleted: false,
            limited.Assertions.Count,
            limited.Edges.Count,
            now,
            cancellationToken);

        return GraphSliceWriteStatus.Applied;
    }

    public async Task<GraphSliceWriteStatus> RemoveSliceAsync(
        RepoId repositoryId,
        long aclVersion,
        CancellationToken cancellationToken = default)
    {
        var (connection, transaction) = RequireTransaction();
        if (!await TryLockFreshAsync(connection, transaction, repositoryId.Value, aclVersion, cancellationToken))
            return GraphSliceWriteStatus.SkippedStale;

        await DeleteRepositoryRowsAsync(connection, transaction, repositoryId.Value, cancellationToken);
        await UpsertSliceAsync(
            connection,
            transaction,
            repositoryId.Value,
            commitSha: null,
            aclVersion,
            isDeleted: true,
            nodeCount: 0,
            edgeCount: 0,
            DateTimeOffset.UtcNow,
            cancellationToken);

        return GraphSliceWriteStatus.Applied;
    }

    private (NpgsqlConnection Connection, NpgsqlTransaction Transaction) RequireTransaction()
    {
        if (dbSession.Connection is null || dbSession.Transaction is null)
            throw new InvalidOperationException("An active UoW transaction is required to write a graph slice.");

        return (dbSession.Connection, dbSession.Transaction);
    }

    private static async Task<bool> TryLockFreshAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid repositoryId,
        long aclVersion,
        CancellationToken cancellationToken)
    {
        if (aclVersion < 1)
            throw new ArgumentOutOfRangeException(nameof(aclVersion), aclVersion, "ACL version must be at least 1.");

        const string sql = """
            SELECT count(*) FROM (SELECT pg_advisory_xact_lock(hashtextextended('graph-slice:' || @RepositoryId::text, 0))) AS l;
            SELECT acl_version AS AclVersion, is_deleted AS IsDeleted
            FROM software_knowledge.graph_slices
            WHERE repository_id = @RepositoryId;
            """;

        await using var reader = await connection.QueryMultipleAsync(new CommandDefinition(
            sql,
            new { RepositoryId = repositoryId },
            transaction,
            cancellationToken: cancellationToken));
        await reader.ReadSingleAsync<long>();
        var current = (await reader.ReadAsync<(long AclVersion, bool IsDeleted)>()).ToArray();
        if (current.Length == 0)
            return true;

        var existing = current[0];

        return existing.IsDeleted ? aclVersion > existing.AclVersion : aclVersion >= existing.AclVersion;
    }

    private static Task DeleteRepositoryRowsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid repositoryId,
        CancellationToken cancellationToken) =>
        connection.ExecuteAsync(new CommandDefinition(
            """
            DELETE FROM software_knowledge.graph_edges WHERE repository_id = @RepositoryId;
            DELETE FROM software_knowledge.node_assertions WHERE repository_id = @RepositoryId;
            """,
            new { RepositoryId = repositoryId },
            transaction,
            cancellationToken: cancellationToken));

    private static async Task<Dictionary<string, Guid>> UpsertNodesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RepositoryGraphSlice slice,
        CancellationToken cancellationToken)
    {
        var keys = slice.Assertions.Select(a => a.Key).OrderBy(k => k.Value, StringComparer.Ordinal).ToArray();
        if (keys.Length == 0)
            return new Dictionary<string, Guid>(StringComparer.Ordinal);

        const string sql = """
            INSERT INTO software_knowledge.service_nodes (id, canonical_key, node_kind)
            SELECT n.id, n.canonical_key, n.node_kind
            FROM unnest(@Ids::uuid[], @Keys::text[], @Kinds::text[]) AS n(id, canonical_key, node_kind)
            ORDER BY n.canonical_key
            ON CONFLICT (canonical_key) DO UPDATE SET canonical_key = EXCLUDED.canonical_key
            RETURNING id AS Id, canonical_key AS CanonicalKey;
            """;

        var rows = await connection.QueryAsync<(Guid Id, string CanonicalKey)>(new CommandDefinition(
            sql,
            new
            {
                Ids = keys.Select(_ => Guid.NewGuid()).ToArray(),
                Keys = keys.Select(k => k.Value).ToArray(),
                Kinds = keys.Select(k => k.Kind.ToString()).ToArray()
            },
            transaction,
            cancellationToken: cancellationToken));

        return rows.ToDictionary(r => r.CanonicalKey, r => r.Id, StringComparer.Ordinal);
    }

    private static async Task InsertAssertionsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RepositoryGraphSlice slice,
        Dictionary<string, Guid> nodeIds,
        string[] principals,
        long aclVersion,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var assertions = slice.Assertions;
        if (assertions.Count == 0)
            return;

        const string sql = """
            INSERT INTO software_knowledge.node_assertions
                (id, node_id, repository_id, commit_sha, display_name, aliases, metadata_json, evidence_file_path,
                 evidence_start_line, evidence_end_line, provenance, confidence, allowed_principals, acl_version, updated_at)
            SELECT gen_random_uuid(), a.node_id, @RepositoryId, a.commit_sha, a.display_name,
                   ARRAY(SELECT jsonb_array_elements_text(a.aliases::jsonb)), COALESCE(a.metadata::jsonb, '{}'::jsonb),
                   a.path, a.start_line, a.end_line, a.provenance, a.confidence, @Principals, @AclVersion, @Now
            FROM unnest(@NodeIds::uuid[], @Commits::text[], @Names::text[], @Aliases::text[], @Metadata::text[],
                        @Paths::text[], @Starts::int[], @Ends::int[], @Provenances::text[], @Confidences::real[])
                 AS a(node_id, commit_sha, display_name, aliases, metadata, path, start_line, end_line, provenance, confidence);
            """;

        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                RepositoryId = slice.RepositoryId.Value,
                NodeIds = assertions.Select(a => nodeIds[a.Key.Value]).ToArray(),
                Commits = assertions.Select(a => (a.Evidence?.CommitSha ?? slice.CommitSha).Value).ToArray(),
                Names = assertions.Select(a => a.DisplayName).ToArray(),
                Aliases = assertions.Select(a => JsonSerializer.Serialize(a.Aliases)).ToArray(),
                Metadata = assertions.Select(a => a.MetadataJson).ToArray(),
                Paths = assertions.Select(a => a.Evidence?.Path.Value).ToArray(),
                Starts = assertions.Select(a => a.Evidence?.Lines.StartLine).ToArray(),
                Ends = assertions.Select(a => a.Evidence?.Lines.EndLine).ToArray(),
                Provenances = assertions.Select(a => ProvenanceName(a.Provenance)).ToArray(),
                Confidences = assertions.Select(a => (float)a.Confidence).ToArray(),
                Principals = principals,
                AclVersion = aclVersion,
                Now = now
            },
            transaction,
            cancellationToken: cancellationToken));
    }

    private static async Task InsertEdgesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RepositoryGraphSlice slice,
        Dictionary<string, Guid> nodeIds,
        string[] principals,
        long aclVersion,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var edges = slice.Edges;
        if (edges.Count == 0)
            return;

        const string sql = """
            INSERT INTO software_knowledge.graph_edges
                (id, from_node_id, to_node_id, edge_kind, protocol, repository_id, commit_sha, evidence_file_path,
                 evidence_start_line, evidence_end_line, provenance, confidence, allowed_principals, acl_version, updated_at)
            SELECT gen_random_uuid(), e.from_id, e.to_id, e.edge_kind, e.protocol, @RepositoryId, e.commit_sha, e.path,
                   e.start_line, e.end_line, e.provenance, e.confidence, @Principals, @AclVersion, @Now
            FROM unnest(@FromIds::uuid[], @ToIds::uuid[], @Kinds::text[], @Protocols::text[], @Commits::text[],
                        @Paths::text[], @Starts::int[], @Ends::int[], @Provenances::text[], @Confidences::real[])
                 AS e(from_id, to_id, edge_kind, protocol, commit_sha, path, start_line, end_line, provenance, confidence);
            """;

        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                RepositoryId = slice.RepositoryId.Value,
                FromIds = edges.Select(e => nodeIds[e.From.Value]).ToArray(),
                ToIds = edges.Select(e => nodeIds[e.To.Value]).ToArray(),
                Kinds = edges.Select(e => e.Kind.ToString()).ToArray(),
                Protocols = edges.Select(e => e.Protocol.ToString().ToLowerInvariant()).ToArray(),
                Commits = edges.Select(e => e.Evidence.CommitSha.Value).ToArray(),
                Paths = edges.Select(e => e.Evidence.Path.Value).ToArray(),
                Starts = edges.Select(e => e.Evidence.Lines.StartLine).ToArray(),
                Ends = edges.Select(e => e.Evidence.Lines.EndLine).ToArray(),
                Provenances = edges.Select(e => ProvenanceName(e.Provenance)).ToArray(),
                Confidences = edges.Select(e => (float)e.Confidence).ToArray(),
                Principals = principals,
                AclVersion = aclVersion,
                Now = now
            },
            transaction,
            cancellationToken: cancellationToken));
    }

    private static Task UpsertSliceAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid repositoryId,
        string? commitSha,
        long aclVersion,
        bool isDeleted,
        int nodeCount,
        int edgeCount,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        connection.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO software_knowledge.graph_slices
                (repository_id, commit_sha, acl_version, is_deleted, node_count, edge_count, updated_at)
            VALUES (@RepositoryId, @CommitSha, @AclVersion, @IsDeleted, @NodeCount, @EdgeCount, @Now)
            ON CONFLICT (repository_id) DO UPDATE SET
                commit_sha = EXCLUDED.commit_sha,
                acl_version = EXCLUDED.acl_version,
                is_deleted = EXCLUDED.is_deleted,
                node_count = EXCLUDED.node_count,
                edge_count = EXCLUDED.edge_count,
                updated_at = EXCLUDED.updated_at;
            """,
            new
            {
                RepositoryId = repositoryId,
                CommitSha = commitSha,
                AclVersion = aclVersion,
                IsDeleted = isDeleted,
                NodeCount = nodeCount,
                EdgeCount = edgeCount,
                Now = now
            },
            transaction,
            cancellationToken: cancellationToken));

    private static string ProvenanceName(GraphProvenance provenance) => provenance.ToString().ToLowerInvariant();
}

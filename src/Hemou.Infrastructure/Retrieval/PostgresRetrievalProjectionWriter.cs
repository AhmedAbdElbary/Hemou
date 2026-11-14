using System.Text.Json;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Retrieval;
using Hemou.Infrastructure.Persistence;
using Npgsql;
using NpgsqlTypes;
using Pgvector;

namespace Hemou.Infrastructure.Retrieval;

public sealed class PostgresRetrievalProjectionWriter(
    IDbSession dbSession,
    IIndexProfileProvider profileProvider) : IRetrievalProjectionWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task ReplaceDocumentChunksAsync(
        Guid documentId,
        IReadOnlyList<ChunkProjectionInput> chunks,
        IReadOnlyCollection<string> allowedPrincipals,
        string profileName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        ArgumentNullException.ThrowIfNull(allowedPrincipals);

        if (allowedPrincipals.Count == 0)
            throw new ArgumentException("AllowedPrincipals cannot be empty (deny-by-default).", nameof(allowedPrincipals));

        var (connection, transaction) = RequireActiveTransaction();
        var descriptor = profileProvider.Get(profileName);
        var domainProfile = new IndexProfile(
            descriptor.Name,
            descriptor.EmbeddingModel,
            descriptor.EmbeddingDimensions,
            descriptor.FullTextConfig,
            new ChunkingBudget(descriptor.TargetTokens, descriptor.MaxTokens, descriptor.OverlapTokens));

        await DeleteDocumentChunksInternalAsync(connection, transaction, documentId, cancellationToken);

        var principalsArray = allowedPrincipals.ToArray();

        foreach (var input in chunks)
        {
            var locator = new ChunkLocator(
                input.Locator.PageNumber,
                input.Locator.StartLine,
                input.Locator.EndLine,
                input.Locator.SectionPath,
                input.Locator.CharOffset,
                input.Locator.Length,
                input.Locator.BboxLeft,
                input.Locator.BboxBottom,
                input.Locator.BboxRight,
                input.Locator.BboxTop);

            var projection = ChunkProjection.Create(
                Guid.NewGuid(),
                documentId,
                input.Ordinal,
                input.Content,
                locator,
                input.Embedding,
                domainProfile,
                principalsArray,
                input.TokenCount,
                input.DocumentType,
                input.IsCurrentRevision);

            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO retrieval.chunks
                    (id, document_id, ordinal, content, locator, embedding, embedding_model, fts_config, allowed_principals, document_type, is_current_revision, index_profile, token_count)
                VALUES
                    (@id, @document_id, @ordinal, @content, @locator, @embedding, @embedding_model, CAST(@fts_config AS regconfig), @allowed_principals, @document_type, @is_current_revision, @index_profile, @token_count);
                """,
                connection,
                transaction);

            cmd.Parameters.AddWithValue("id", projection.Id);
            cmd.Parameters.AddWithValue("document_id", projection.DocumentId);
            cmd.Parameters.AddWithValue("ordinal", projection.Ordinal);
            cmd.Parameters.AddWithValue("content", projection.Content);
            cmd.Parameters.Add(new NpgsqlParameter("locator", NpgsqlDbType.Jsonb)
            {
                Value = JsonSerializer.Serialize(projection.Locator, JsonOptions)
            });
            cmd.Parameters.AddWithValue("embedding", new Vector(projection.Embedding));
            cmd.Parameters.AddWithValue("embedding_model", projection.EmbeddingModel);
            cmd.Parameters.AddWithValue("fts_config", projection.FtsConfig);
            cmd.Parameters.Add(new NpgsqlParameter("allowed_principals", NpgsqlDbType.Array | NpgsqlDbType.Text)
            {
                Value = principalsArray
            });
            cmd.Parameters.AddWithValue("document_type", projection.DocumentType);
            cmd.Parameters.AddWithValue("is_current_revision", projection.IsCurrentRevision);
            cmd.Parameters.AddWithValue("index_profile", projection.IndexProfile);
            cmd.Parameters.AddWithValue("token_count", projection.TokenCount);

            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    public async Task UpdateDocumentAclAsync(
        Guid documentId,
        IReadOnlyCollection<string> allowedPrincipals,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(allowedPrincipals);
        if (allowedPrincipals.Count == 0)
            throw new ArgumentException("AllowedPrincipals cannot be empty (deny-by-default).", nameof(allowedPrincipals));

        var (connection, transaction) = RequireActiveTransaction();

        await using var cmd = new NpgsqlCommand(
            """
            UPDATE retrieval.chunks
            SET allowed_principals = @allowed_principals
            WHERE document_id = @document_id;
            """,
            connection,
            transaction);

        cmd.Parameters.AddWithValue("document_id", documentId);
        cmd.Parameters.Add(new NpgsqlParameter("allowed_principals", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = allowedPrincipals.ToArray()
        });

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateRevisionStatusAsync(
        IReadOnlyCollection<Guid> documentIds,
        bool isCurrentRevision,
        string? documentType = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(documentIds);
        if (documentIds.Count == 0)
            return;

        var (connection, transaction) = RequireActiveTransaction();

        await using var cmd = new NpgsqlCommand(
            """
            UPDATE retrieval.chunks
            SET is_current_revision = @is_current_revision,
                document_type = COALESCE(@document_type, document_type)
            WHERE document_id = ANY(@document_ids);
            """,
            connection,
            transaction);

        cmd.Parameters.Add(new NpgsqlParameter("document_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid)
        {
            Value = documentIds.ToArray()
        });
        cmd.Parameters.AddWithValue("is_current_revision", isCurrentRevision);
        cmd.Parameters.Add(new NpgsqlParameter("document_type", NpgsqlDbType.Text)
        {
            Value = string.IsNullOrWhiteSpace(documentType) ? DBNull.Value : documentType.Trim()
        });

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteDocumentChunksAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        var (connection, transaction) = RequireActiveTransaction();
        await DeleteDocumentChunksInternalAsync(connection, transaction, documentId, cancellationToken);
    }

    private (NpgsqlConnection Connection, NpgsqlTransaction Transaction) RequireActiveTransaction()
    {
        if (dbSession.Connection is null || dbSession.Transaction is null)
            throw new InvalidOperationException("An active UoW transaction is required to write retrieval projections.");

        return (dbSession.Connection, dbSession.Transaction);
    }

    private static async Task DeleteDocumentChunksInternalAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid documentId,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand(
            "DELETE FROM retrieval.chunks WHERE document_id = @document_id;",
            connection,
            transaction);
        cmd.Parameters.AddWithValue("document_id", documentId);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}

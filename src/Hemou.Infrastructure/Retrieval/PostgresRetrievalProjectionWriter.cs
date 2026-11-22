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

            UPDATE retrieval.document_metadata
            SET allowed_principals = @allowed_principals,
                updated_at = now()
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

            UPDATE retrieval.document_metadata
            SET is_current_revision = @is_current_revision,
                document_type = COALESCE(@document_type, document_type),
                updated_at = now()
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

    public async Task UpsertDocumentMetadataAsync(
        DocumentMetadataProjectionInput metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(metadata.AllowedPrincipals);
        ArgumentNullException.ThrowIfNull(metadata.Metadata);

        if (metadata.AllowedPrincipals.Count == 0)
            throw new ArgumentException("AllowedPrincipals cannot be empty (deny-by-default).", nameof(metadata));

        var (connection, transaction) = RequireActiveTransaction();
        var principalsArray = metadata.AllowedPrincipals.ToArray();

        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO retrieval.document_metadata
                (document_id, source, title, document_type, revision_label, is_current_revision, allowed_principals, metadata, updated_at)
            VALUES
                (@document_id, @source, @title, @document_type, @revision_label, @is_current_revision, @allowed_principals, @metadata, now())
            ON CONFLICT (document_id) DO UPDATE SET
                source = EXCLUDED.source,
                title = EXCLUDED.title,
                document_type = EXCLUDED.document_type,
                revision_label = EXCLUDED.revision_label,
                is_current_revision = EXCLUDED.is_current_revision,
                allowed_principals = EXCLUDED.allowed_principals,
                metadata = EXCLUDED.metadata,
                updated_at = now();
            """,
            connection,
            transaction);

        cmd.Parameters.AddWithValue("document_id", metadata.DocumentId);
        cmd.Parameters.AddWithValue("source", metadata.Source);
        cmd.Parameters.AddWithValue("title", metadata.Title);
        cmd.Parameters.AddWithValue("document_type", string.IsNullOrWhiteSpace(metadata.DocumentType) ? "Generic" : metadata.DocumentType.Trim());
        cmd.Parameters.Add(new NpgsqlParameter("revision_label", NpgsqlDbType.Text)
        {
            Value = string.IsNullOrWhiteSpace(metadata.RevisionLabel) ? DBNull.Value : metadata.RevisionLabel.Trim()
        });
        cmd.Parameters.AddWithValue("is_current_revision", metadata.IsCurrentRevision);
        cmd.Parameters.Add(new NpgsqlParameter("allowed_principals", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = principalsArray
        });
        cmd.Parameters.Add(new NpgsqlParameter("metadata", NpgsqlDbType.Jsonb)
        {
            Value = JsonSerializer.Serialize(metadata.Metadata, JsonOptions)
        });

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task DeleteDocumentMetadataAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        var (connection, transaction) = RequireActiveTransaction();

        await using var cmd = new NpgsqlCommand(
            "DELETE FROM retrieval.document_metadata WHERE document_id = @document_id;",
            connection,
            transaction);
        cmd.Parameters.AddWithValue("document_id", documentId);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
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

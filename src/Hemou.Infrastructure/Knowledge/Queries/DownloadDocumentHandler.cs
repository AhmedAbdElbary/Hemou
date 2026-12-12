using Dapper;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Queries;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Persistence;
using Mediator;

namespace Hemou.Infrastructure.Knowledge.Queries;

public sealed class DownloadDocumentHandler(
    IDbConnectionFactory connectionFactory,
    IBlobStore blobStore)
    : IQueryHandler<DownloadDocumentQuery, DocumentDownloadDto?>
{
    public async ValueTask<DocumentDownloadDto?> Handle(
        DownloadDocumentQuery query,
        CancellationToken cancellationToken)
    {
        if (query.CallerPrincipals.Count == 0)
            return null;

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);

        var row = await conn.QuerySingleOrDefaultAsync<(string FileName, string DetectedMimeType, string BlobHash)>(
            """
            WITH RECURSIVE ancestor_chain AS (
                SELECT id, parent_document_id, allowed_principals, status
                FROM knowledge.documents
                WHERE id = @id
                UNION ALL
                SELECT p.id, p.parent_document_id, p.allowed_principals, p.status
                FROM knowledge.documents p
                JOIN ancestor_chain a ON a.parent_document_id = p.id
            )
            SELECT d.file_name AS FileName,
                   d.detected_mime_type AS DetectedMimeType,
                   d.blob_hash AS BlobHash
            FROM knowledge.documents d
            WHERE d.id = @id
              AND d.status <> 'Deleted'
              AND d.allowed_principals && @principals
              AND NOT EXISTS (
                  SELECT 1 FROM ancestor_chain a
                  WHERE a.status = 'Deleted' OR NOT (a.allowed_principals && @principals)
              );
            """,
            new { id = query.DocumentId, principals = query.CallerPrincipals.ToArray() });

        if (string.IsNullOrEmpty(row.BlobHash))
            return null;

        var blobHash = BlobHash.Parse(row.BlobHash.TrimEnd());
        if (!await blobStore.ExistsAsync(blobHash, cancellationToken))
            return null;

        var stream = await blobStore.OpenReadAsync(blobHash, cancellationToken);
        return new DocumentDownloadDto(row.FileName, row.DetectedMimeType, stream);
    }
}

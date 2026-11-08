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
            SELECT file_name AS FileName,
                   detected_mime_type AS DetectedMimeType,
                   blob_hash AS BlobHash
            FROM knowledge.documents
            WHERE id = @id
              AND status <> 'Deleted'
              AND allowed_principals && @principals;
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

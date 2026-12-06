using System.Text;
using Dapper;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Queries;
using Hemou.Domain.Knowledge;
using Mediator;
using Npgsql;

namespace Hemou.Infrastructure.Knowledge.Queries;

public sealed class GetDocumentPreviewQueryHandler(
    NpgsqlDataSource dataSource,
    IBlobStore blobStore)
    : IQueryHandler<GetDocumentPreviewQuery, DocumentPreviewDto?>
{
    public async ValueTask<DocumentPreviewDto?> Handle(
        GetDocumentPreviewQuery query,
        CancellationToken cancellationToken)
    {
        if (query.CallerPrincipals.Count == 0)
            return null;

        await using var conn = await dataSource.OpenConnectionAsync(cancellationToken);
        var row = await conn.QuerySingleOrDefaultAsync<(Guid Id, string Title, string FileName, string DetectedMimeType, string BlobHash)>(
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
            SELECT id, title, file_name, detected_mime_type, blob_hash
            FROM knowledge.documents
            WHERE id = @id
              AND status <> 'Deleted'
              AND allowed_principals && @principals
              AND NOT EXISTS (
                  SELECT 1 FROM ancestor_chain a
                  WHERE a.status = 'Deleted' OR NOT (a.allowed_principals && @principals)
              );
            """,
            new { id = query.DocumentId, principals = query.CallerPrincipals.ToArray() });

        if (row.Id == Guid.Empty)
            return null;

        var isPdf = string.Equals(row.DetectedMimeType, "application/pdf", StringComparison.OrdinalIgnoreCase) ||
                    row.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

        if (isPdf)
        {
            return new DocumentPreviewDto(
                row.Id,
                row.Title,
                row.FileName,
                row.DetectedMimeType,
                PreviewKind: "pdf",
                TextContent: null,
                SupportsPdfRegionViewer: true);
        }

        var isMarkdown = string.Equals(row.DetectedMimeType, "text/markdown", StringComparison.OrdinalIgnoreCase) ||
                         row.FileName.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
                         row.FileName.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase);

        await using var stream = await blobStore.OpenReadAsync(BlobHash.Parse(row.BlobHash.TrimEnd()), cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var text = await reader.ReadToEndAsync(cancellationToken);

        return new DocumentPreviewDto(
            row.Id,
            row.Title,
            row.FileName,
            row.DetectedMimeType,
            PreviewKind: isMarkdown ? "markdown" : "text",
            TextContent: text,
            SupportsPdfRegionViewer: false);
    }
}

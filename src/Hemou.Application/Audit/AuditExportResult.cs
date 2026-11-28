namespace Hemou.Application.Audit;

public sealed record AuditExportResult(
    string ContentType,
    string FileName,
    string Content);

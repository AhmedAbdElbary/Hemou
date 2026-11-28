using Mediator;

namespace Hemou.Application.Audit;

public sealed record ExportAuditEntriesQuery(
    AuditFilter Filter,
    AuditExportFormat Format) : IQuery<AuditExportResult>;

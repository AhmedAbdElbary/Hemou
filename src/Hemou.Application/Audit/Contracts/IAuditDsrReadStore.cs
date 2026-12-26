namespace Hemou.Application.Audit.Contracts;

public interface IAuditDsrReadStore
{
    Task<IReadOnlyList<DsrAuditEntryExportDto>> ExportSubjectDataAsync(
        string subjectId,
        CancellationToken cancellationToken = default);
}

namespace Hemou.Application.Knowledge.Contracts;

public interface IKnowledgeDsrReadStore
{
    Task<IReadOnlyList<DsrDocumentExportDto>> ExportSubjectDataAsync(
        string subjectId,
        CancellationToken cancellationToken = default);
}

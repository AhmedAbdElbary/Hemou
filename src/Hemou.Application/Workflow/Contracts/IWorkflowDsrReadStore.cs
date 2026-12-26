namespace Hemou.Application.Workflow.Contracts;

public interface IWorkflowDsrReadStore
{
    Task<DsrWorkflowExportDto> ExportSubjectDataAsync(
        string subjectId,
        CancellationToken cancellationToken = default);
}

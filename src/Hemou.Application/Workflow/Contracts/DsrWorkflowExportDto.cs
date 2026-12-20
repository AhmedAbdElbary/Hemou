namespace Hemou.Application.Workflow.Contracts;

public sealed record DsrWorkflowExportDto(
    IReadOnlyList<DsrWorkflowRunExportDto> WorkflowRuns,
    IReadOnlyList<DsrApprovalRequestExportDto> ApprovalRequests);

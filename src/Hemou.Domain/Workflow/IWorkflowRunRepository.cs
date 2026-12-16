namespace Hemou.Domain.Workflow;

public interface IWorkflowRunRepository
{
    Task<WorkflowRun?> GetByIdAsync(WorkflowRunId id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WorkflowRun>> ListStrandedForExecutedApprovalsAsync(
        int batchSize,
        CancellationToken cancellationToken = default);
    Task AddAsync(WorkflowRun run, CancellationToken cancellationToken = default);
    Task UpdateAsync(WorkflowRun run, CancellationToken cancellationToken = default);
}

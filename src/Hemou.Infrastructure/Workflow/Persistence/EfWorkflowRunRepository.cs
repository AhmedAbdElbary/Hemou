using Hemou.Domain.Workflow;
using Hemou.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Hemou.Infrastructure.Workflow.Persistence;

public sealed class EfWorkflowRunRepository(HemouWriteDbContext dbContext) : IWorkflowRunRepository
{
    public async Task<WorkflowRun?> GetByIdAsync(WorkflowRunId id, CancellationToken cancellationToken = default) =>
        await dbContext.Set<WorkflowRun>()
            .Include(r => r.Steps)
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);

    public async Task<IReadOnlyList<WorkflowRunId>> ListStrandedRunIdsForExecutedApprovalsAsync(
        int batchSize,
        IReadOnlyCollection<WorkflowRunId>? excludeRunIds = null,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.Set<WorkflowRun>()
            .AsNoTracking()
            .Where(r =>
                (r.Status == WorkflowStatus.WaitingForApproval || r.Status == WorkflowStatus.Running) &&
                dbContext.Set<ApprovalRequest>().Any(a =>
                    a.Status == ApprovalStatus.Executed &&
                    a.WorkflowRunId == r.Id));

        if (excludeRunIds is { Count: > 0 })
            query = query.Where(r => !excludeRunIds.Contains(r.Id));

        return await query
            .OrderBy(r => r.UpdatedAtUtc)
            .Select(r => r.Id)
            .Take(Math.Max(1, batchSize))
            .ToArrayAsync(cancellationToken);
    }

    public Task AddAsync(WorkflowRun run, CancellationToken cancellationToken = default)
    {
        dbContext.Set<WorkflowRun>().Add(run);
        return Task.CompletedTask;
    }

    public async Task UpdateAsync(WorkflowRun run, CancellationToken cancellationToken = default)
    {
        if (dbContext.Entry(run).State == EntityState.Detached)
            dbContext.Set<WorkflowRun>().Update(run);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new ConcurrencyConflictException("Workflow run was modified concurrently.", ex);
        }
    }
}

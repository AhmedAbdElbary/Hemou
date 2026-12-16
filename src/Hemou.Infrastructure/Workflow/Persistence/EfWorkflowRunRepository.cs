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

    public Task AddAsync(WorkflowRun run, CancellationToken cancellationToken = default)
    {
        dbContext.Set<WorkflowRun>().Add(run);
        return Task.CompletedTask;
    }

    public async Task UpdateAsync(WorkflowRun run, CancellationToken cancellationToken = default)
    {
        if (dbContext.Entry(run).State == EntityState.Detached)
            dbContext.Set<WorkflowRun>().Update(run);

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}

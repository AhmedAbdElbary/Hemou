using Hemou.Domain.Evaluation;
using Hemou.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Hemou.Infrastructure.Evaluation;

public sealed class EfEvalRunRepository(HemouWriteDbContext dbContext) : IEvalRunRepository
{
    public void Add(EvalRun run) =>
        dbContext.Set<EvalRun>().Add(run);

    public Task<EvalRun?> GetAsync(EvalRunId id, CancellationToken cancellationToken = default) =>
        dbContext.Set<EvalRun>()
            .Include(r => r.Results)
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
}

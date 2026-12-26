using Hemou.Domain.Identity;
using Hemou.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Hemou.Infrastructure.Identity;

public sealed class PostgresDataSubjectRequestRepository(HemouWriteDbContext dbContext)
    : IDataSubjectRequestRepository
{
    public Task<DataSubjectRequest?> GetByIdAsync(
        DataSubjectRequestId id,
        CancellationToken cancellationToken = default) =>
        dbContext.Set<DataSubjectRequest>()
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task AddAsync(
        DataSubjectRequest request,
        CancellationToken cancellationToken = default)
    {
        await dbContext.Set<DataSubjectRequest>().AddAsync(request, cancellationToken);
    }
}

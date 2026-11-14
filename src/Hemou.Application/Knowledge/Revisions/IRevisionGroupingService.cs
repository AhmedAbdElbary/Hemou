using Hemou.Domain.Knowledge;

namespace Hemou.Application.Knowledge.Revisions;

public interface IRevisionGroupingService
{
    Task<bool> GroupAndSyncRevisionAsync(
        Document document,
        CancellationToken cancellationToken = default);
}

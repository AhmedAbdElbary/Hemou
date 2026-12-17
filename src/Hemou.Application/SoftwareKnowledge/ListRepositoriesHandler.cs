using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.SoftwareKnowledge;

public sealed class ListRepositoriesHandler(ICodeRepositoryReadStore readStore)
    : IQueryHandler<ListRepositoriesQuery, Result<IReadOnlyList<CodeRepositoryDto>>>
{
    public async ValueTask<Result<IReadOnlyList<CodeRepositoryDto>>> Handle(
        ListRepositoriesQuery query,
        CancellationToken cancellationToken)
    {
        if (query.CallerPrincipals.Count == 0)
            return Result.Success<IReadOnlyList<CodeRepositoryDto>>([]);

        var items = await readStore.ListAsync(query.CallerPrincipals, cancellationToken);
        return Result.Success(items);
    }
}

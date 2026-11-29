using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.SoftwareKnowledge;

public sealed class SearchCodeSymbolsHandler(ICodeSymbolReadStore readStore)
    : IQueryHandler<SearchCodeSymbolsQuery, Result<IReadOnlyList<CodeSymbolDto>>>
{
    public async ValueTask<Result<IReadOnlyList<CodeSymbolDto>>> Handle(
        SearchCodeSymbolsQuery query,
        CancellationToken cancellationToken)
    {
        if (query.CallerPrincipals.Count == 0)
            return Result.Success<IReadOnlyList<CodeSymbolDto>>([]);

        var items = await readStore.SearchAsync(query, cancellationToken);
        return Result.Success(items);
    }
}

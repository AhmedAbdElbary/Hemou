using Mediator;

namespace Hemou.Application.Evaluation;

public sealed class ListEvalRunsQueryHandler(IEvalReadStore readStore)
    : IQueryHandler<ListEvalRunsQuery, IReadOnlyList<EvalRunSummaryDto>>
{
    public async ValueTask<IReadOnlyList<EvalRunSummaryDto>> Handle(
        ListEvalRunsQuery query,
        CancellationToken cancellationToken) =>
        await readStore.ListRunsAsync(query.Limit, cancellationToken);
}

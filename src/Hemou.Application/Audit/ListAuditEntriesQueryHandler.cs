using Mediator;

namespace Hemou.Application.Audit;

public sealed class ListAuditEntriesQueryHandler(IAuditReadStore readStore)
    : IQueryHandler<ListAuditEntriesQuery, IReadOnlyList<AuditEntryDto>>
{
    public async ValueTask<IReadOnlyList<AuditEntryDto>> Handle(
        ListAuditEntriesQuery query,
        CancellationToken cancellationToken) =>
        await readStore.ListAsync(query.Filter, cancellationToken);
}

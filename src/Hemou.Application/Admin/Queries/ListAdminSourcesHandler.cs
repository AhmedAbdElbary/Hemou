using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed class ListAdminSourcesHandler(IAdminConfigurationReadStore readStore)
    : IQueryHandler<ListAdminSourcesQuery, IReadOnlyList<AdminSourceDto>>
{
    public async ValueTask<IReadOnlyList<AdminSourceDto>> Handle(ListAdminSourcesQuery query, CancellationToken cancellationToken) =>
        await readStore.ListSourcesAsync(cancellationToken);
}

using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed class ListAdminFormatsHandler(IAdminConfigurationReadStore readStore)
    : IQueryHandler<ListAdminFormatsQuery, IReadOnlyList<AdminFormatDto>>
{
    public async ValueTask<IReadOnlyList<AdminFormatDto>> Handle(ListAdminFormatsQuery query, CancellationToken cancellationToken) =>
        await readStore.ListFormatsAsync(cancellationToken);
}

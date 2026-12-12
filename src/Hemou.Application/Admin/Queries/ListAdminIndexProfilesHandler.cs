using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed class ListAdminIndexProfilesHandler(IAdminConfigurationReadStore readStore)
    : IQueryHandler<ListAdminIndexProfilesQuery, IReadOnlyList<AdminIndexProfileDto>>
{
    public async ValueTask<IReadOnlyList<AdminIndexProfileDto>> Handle(ListAdminIndexProfilesQuery query, CancellationToken cancellationToken) =>
        await readStore.ListIndexProfilesAsync(cancellationToken);
}

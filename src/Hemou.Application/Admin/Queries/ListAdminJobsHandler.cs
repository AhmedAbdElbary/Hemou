using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed class ListAdminJobsHandler(IAdminConfigurationReadStore readStore)
    : IQueryHandler<ListAdminJobsQuery, AdminJobsPageDto>
{
    public async ValueTask<AdminJobsPageDto> Handle(ListAdminJobsQuery query, CancellationToken cancellationToken) =>
        await readStore.ListJobsAsync(query.Status, query.Source, query.Limit, query.Offset, cancellationToken);
}

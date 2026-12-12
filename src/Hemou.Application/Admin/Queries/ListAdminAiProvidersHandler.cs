using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed class ListAdminAiProvidersHandler(IAdminConfigurationReadStore readStore)
    : IQueryHandler<ListAdminAiProvidersQuery, IReadOnlyList<AdminAiProviderDto>>
{
    public async ValueTask<IReadOnlyList<AdminAiProviderDto>> Handle(ListAdminAiProvidersQuery query, CancellationToken cancellationToken) =>
        await readStore.ListAiProvidersAsync(cancellationToken);
}

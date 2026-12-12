using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed class ListAdminTemplatesHandler(IAdminConfigurationReadStore readStore)
    : IQueryHandler<ListAdminTemplatesQuery, IReadOnlyList<AdminTemplateDto>>
{
    public async ValueTask<IReadOnlyList<AdminTemplateDto>> Handle(ListAdminTemplatesQuery query, CancellationToken cancellationToken) =>
        await readStore.ListTemplatesAsync(cancellationToken);
}

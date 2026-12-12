using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed class ListAdminDocumentTypesHandler(IAdminConfigurationReadStore readStore)
    : IQueryHandler<ListAdminDocumentTypesQuery, IReadOnlyList<AdminDocumentTypeDto>>
{
    public async ValueTask<IReadOnlyList<AdminDocumentTypeDto>> Handle(ListAdminDocumentTypesQuery query, CancellationToken cancellationToken) =>
        await readStore.ListDocumentTypesAsync(cancellationToken);
}

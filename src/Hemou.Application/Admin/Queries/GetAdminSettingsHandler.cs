using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed class GetAdminSettingsHandler(IAdminConfigurationReadStore readStore)
    : IQueryHandler<GetAdminSettingsQuery, AdminSettingsDto>
{
    public async ValueTask<AdminSettingsDto> Handle(GetAdminSettingsQuery query, CancellationToken cancellationToken) =>
        await readStore.GetSettingsAsync(cancellationToken);
}

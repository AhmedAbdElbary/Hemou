using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed record ListAdminAiProvidersQuery : IQuery<IReadOnlyList<AdminAiProviderDto>>;

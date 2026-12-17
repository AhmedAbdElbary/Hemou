using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed record ListAdminSourcesQuery : IQuery<IReadOnlyList<AdminSourceDto>>;

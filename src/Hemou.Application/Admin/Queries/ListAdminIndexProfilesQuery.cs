using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed record ListAdminIndexProfilesQuery : IQuery<IReadOnlyList<AdminIndexProfileDto>>;

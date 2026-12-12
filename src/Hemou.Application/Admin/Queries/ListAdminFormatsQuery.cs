using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed record ListAdminFormatsQuery : IQuery<IReadOnlyList<AdminFormatDto>>;

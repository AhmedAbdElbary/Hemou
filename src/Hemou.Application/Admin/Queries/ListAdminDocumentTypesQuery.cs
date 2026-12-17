using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed record ListAdminDocumentTypesQuery : IQuery<IReadOnlyList<AdminDocumentTypeDto>>;

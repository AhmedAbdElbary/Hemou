using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed record ListAdminTemplatesQuery : IQuery<IReadOnlyList<AdminTemplateDto>>;

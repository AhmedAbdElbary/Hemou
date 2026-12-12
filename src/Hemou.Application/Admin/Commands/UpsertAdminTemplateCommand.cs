using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed record UpsertAdminTemplateCommand(string Id, AdminTemplateDto Request, string ActorPrincipal)
    : ICommand<Result<AdminTemplateDto>>;

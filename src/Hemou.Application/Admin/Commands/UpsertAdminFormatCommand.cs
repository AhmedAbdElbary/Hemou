using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed record UpsertAdminFormatCommand(string Name, AdminFormatDto Request, string ActorPrincipal)
    : ICommand<Result<AdminFormatDto>>;

using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed record UpsertAdminSourceCommand(string Name, AdminSourceDto Request, string ActorPrincipal)
    : ICommand<Result<AdminSourceDto>>;

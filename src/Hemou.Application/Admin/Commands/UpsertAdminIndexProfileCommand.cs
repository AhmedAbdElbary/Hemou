using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed record UpsertAdminIndexProfileCommand(string Name, AdminIndexProfileDto Request, string ActorPrincipal)
    : ICommand<Result<AdminIndexProfileDto>>;

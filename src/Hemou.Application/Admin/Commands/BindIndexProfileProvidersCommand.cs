using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed record BindIndexProfileProvidersCommand(
    string Name,
    AdminIndexProfileProvidersRequest Request,
    string ActorPrincipal) : ICommand<Result<AdminIndexProfileDto>>;

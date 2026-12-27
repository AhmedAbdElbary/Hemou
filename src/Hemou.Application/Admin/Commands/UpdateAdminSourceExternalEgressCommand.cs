using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed record UpdateAdminSourceExternalEgressCommand(
    string Name,
    AdminSourceExternalEgressRequest Request,
    string ActorPrincipal) : ICommand<Result<AdminSourceDto>>;

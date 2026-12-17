using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed record RetryAdminJobCommand(Guid JobId, string ActorPrincipal)
    : ICommand<Result<AdminJobDto>>;

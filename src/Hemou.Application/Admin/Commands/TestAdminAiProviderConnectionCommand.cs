using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed record TestAdminAiProviderConnectionCommand(
    string Id,
    string ActorPrincipal) : ICommand<Result<AdminAiProviderTestConnectionResult>>;

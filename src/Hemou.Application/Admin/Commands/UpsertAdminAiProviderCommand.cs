using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed record UpsertAdminAiProviderCommand(string Id, AdminAiProviderUpsertRequest Request, string ActorPrincipal)
    : ICommand<Result<AdminAiProviderDto>>;

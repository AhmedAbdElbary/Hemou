using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed record UpsertAdminDocumentTypeCommand(string Name, AdminDocumentTypeDto Request, string ActorPrincipal)
    : ICommand<Result<AdminDocumentTypeDto>>;

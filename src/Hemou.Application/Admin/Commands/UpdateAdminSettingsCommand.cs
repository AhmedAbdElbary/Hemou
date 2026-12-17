using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed record UpdateAdminSettingsCommand(AdminSettingsDto Request, string ActorPrincipal)
    : ICommand<Result<AdminSettingsDto>>;

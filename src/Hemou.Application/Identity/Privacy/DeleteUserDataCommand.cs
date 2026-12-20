using Hemou.Application.Common;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Identity.Privacy;

public sealed record DeleteUserDataCommand(
    string? SubjectId,
    string? Reason,
    IReadOnlyList<string>? SubjectAliases = null) : ICommand<Result<DataSubjectRequestDto>>, ITransactionalCommand;

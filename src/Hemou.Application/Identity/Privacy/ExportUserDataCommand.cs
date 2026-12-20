using Hemou.Application.Common;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Identity.Privacy;

public sealed record ExportUserDataCommand(
    string? SubjectId,
    string? Reason) : ICommand<Result<DataSubjectRequestDto>>, ITransactionalCommand;

using Hemou.Application.Common;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Knowledge;

public sealed record StartIngestionJobCommand(string Source)
    : ICommand<Result<Guid>>, ITransactionalCommand;

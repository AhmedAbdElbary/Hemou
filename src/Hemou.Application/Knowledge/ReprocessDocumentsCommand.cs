using Hemou.Application.Common;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Knowledge;

public sealed record ReprocessDocumentsCommand(
    string? Source = null,
    bool OnlyOutdated = false) : ICommand<Result<IReadOnlyList<Guid>>>, ITransactionalCommand;

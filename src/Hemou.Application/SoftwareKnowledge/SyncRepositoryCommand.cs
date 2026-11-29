using Hemou.Application.Common;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.SoftwareKnowledge;

public sealed record SyncRepositoryCommand(
    string RepositoryName,
    string ActorPrincipal = "system:sync",
    string? CorrelationId = null) : ICommand<Result<SyncRepositoryOutcome>>, ITransactionalCommand;

using Hemou.Domain.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge.Graph;
using Hemou.SharedKernel;
using Mediator;
using Microsoft.Extensions.Logging;

namespace Hemou.Application.SoftwareKnowledge.Graph;

public sealed class RebuildRepositoryGraphSliceHandler(
    IGraphSourceProvider sourceProvider,
    IServiceIdentityResolver identityResolver,
    IEnumerable<IServiceGraphExtractor> extractors,
    IServiceGraphRepository graphRepository,
    ILogger<RebuildRepositoryGraphSliceHandler> logger)
    : ICommandHandler<RebuildRepositoryGraphSliceCommand, Result<RebuildRepositoryGraphSliceOutcome>>
{
    public async ValueTask<Result<RebuildRepositoryGraphSliceOutcome>> Handle(
        RebuildRepositoryGraphSliceCommand command,
        CancellationToken cancellationToken)
    {
        var repositoryId = RepoId.From(command.RepositoryId);
        if (command.Removed)
        {
            var removed = await graphRepository.RemoveSliceAsync(repositoryId, command.AclVersion, cancellationToken);
            return Result.Success(new RebuildRepositoryGraphSliceOutcome(removed, 0, 0));
        }

        var commitSha = CommitSha.Parse(command.CommitSha);
        var files = await sourceProvider.LoadAsync(command.RepositoryId, command.CommitSha, command.ChangedFiles, cancellationToken);
        var owner = identityResolver.ResolveService(command.RepositoryName);
        var context = new GraphExtractionContext(repositoryId, command.RepositoryName, commitSha, files, owner);

        var assertions = new List<NodeAssertion>
        {
            new(owner, owner.DefaultDisplayName, GraphProvenance.Declared, 1.0, aliases: [command.RepositoryName])
        };
        var edges = new List<GraphEdge>();
        foreach (var extractor in extractors)
        {
            try
            {
                var result = await extractor.ExtractAsync(context, cancellationToken);
                assertions.AddRange(result.Assertions);
                edges.AddRange(result.Edges);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(
                    ex,
                    "Graph extractor {Extractor} failed for repository {RepositoryName}; its facts are skipped.",
                    extractor.GetType().Name,
                    command.RepositoryName);
            }
        }

        var slice = RepositoryGraphSlice.Create(repositoryId, commitSha, assertions, edges);
        var status = await graphRepository.ReplaceSliceAsync(slice, command.AllowedPrincipals, command.AclVersion, cancellationToken);
        logger.LogInformation(
            "Graph slice for repository {RepositoryName} at {CommitSha}: {Status} ({NodeCount} nodes, {EdgeCount} edges).",
            command.RepositoryName,
            commitSha.Value,
            status,
            slice.Assertions.Count,
            slice.Edges.Count);

        return Result.Success(new RebuildRepositoryGraphSliceOutcome(status, slice.Assertions.Count, slice.Edges.Count));
    }
}

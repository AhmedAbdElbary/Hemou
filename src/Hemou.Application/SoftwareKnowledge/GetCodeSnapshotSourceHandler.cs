using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.SoftwareKnowledge;

public sealed class GetCodeSnapshotSourceHandler(ICodeSnapshotReadStore readStore)
    : IQueryHandler<GetCodeSnapshotSourceQuery, Result<CodeSnapshotSourceDto>>
{
    public async ValueTask<Result<CodeSnapshotSourceDto>> Handle(
        GetCodeSnapshotSourceQuery query,
        CancellationToken cancellationToken)
    {
        if (query.CallerPrincipals.Count == 0)
        {
            return Result.Failure<CodeSnapshotSourceDto>(new DomainError(
                "software_knowledge.forbidden",
                "Caller principals are required."));
        }

        var snapshot = await readStore.GetSourceAsync(query, cancellationToken);
        if (snapshot is null)
        {
            return Result.Failure<CodeSnapshotSourceDto>(new DomainError(
                "software_knowledge.snapshot_not_found",
                $"Snapshot '{query.RepositoryName}/{query.RelativePath}@{query.CommitSha}' was not found."));
        }

        return Result.Success(snapshot);
    }
}

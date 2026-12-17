using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record GetCodeSnapshotSourceQuery(
    string RepositoryName,
    string CommitSha,
    string RelativePath,
    IReadOnlyCollection<string> CallerPrincipals) : IQuery<Result<CodeSnapshotSourceDto>>;

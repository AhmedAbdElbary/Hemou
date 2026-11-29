using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.SoftwareKnowledge;

public sealed record ListRepositoriesQuery(
    IReadOnlyCollection<string> CallerPrincipals) : IQuery<Result<IReadOnlyList<CodeRepositoryDto>>>;

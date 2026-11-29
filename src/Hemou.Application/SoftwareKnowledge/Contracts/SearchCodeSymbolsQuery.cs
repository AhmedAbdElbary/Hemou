using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record SearchCodeSymbolsQuery(
    string Query,
    IReadOnlyCollection<string> CallerPrincipals,
    string? RepositoryName = null,
    string? Language = null,
    string? Kind = null,
    int Limit = 20) : IQuery<Result<IReadOnlyList<CodeSymbolDto>>>;

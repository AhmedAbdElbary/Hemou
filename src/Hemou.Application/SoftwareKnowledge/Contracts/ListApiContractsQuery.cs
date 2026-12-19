using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record ListApiContractsQuery(
    int Page,
    int PageSize,
    string? Kind,
    Guid? RepositoryId,
    string? Path,
    IReadOnlyCollection<string> CallerPrincipals) : IQuery<Result<ApiContractPageDto>>;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record GetApiContractQuery(
    Guid Id,
    IReadOnlyCollection<string> CallerPrincipals) : IQuery<Result<ApiContractDetailDto>>;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.SoftwareKnowledge;

public sealed class GetApiContractHandler(IApiContractReadStore readStore)
    : IQueryHandler<GetApiContractQuery, Result<ApiContractDetailDto>>
{
    public async ValueTask<Result<ApiContractDetailDto>> Handle(
        GetApiContractQuery query,
        CancellationToken cancellationToken)
    {
        var contract = query.CallerPrincipals.Count == 0
            ? null
            : await readStore.GetAsync(query, cancellationToken);

        // Unauthorized and missing contracts are indistinguishable to avoid leaking existence.
        if (contract is null)
        {
            return Result.Failure<ApiContractDetailDto>(new DomainError(
                "software_knowledge.api_contract_not_found",
                $"API contract '{query.Id}' was not found."));
        }

        return Result.Success(contract);
    }
}
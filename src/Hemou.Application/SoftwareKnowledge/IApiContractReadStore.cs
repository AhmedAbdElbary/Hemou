using Hemou.Application.SoftwareKnowledge.Contracts;

namespace Hemou.Application.SoftwareKnowledge;

public interface IApiContractReadStore
{
    Task<ApiContractPageDto> ListAsync(
        ListApiContractsQuery query,
        CancellationToken cancellationToken = default);

    Task<ApiContractDetailDto?> GetAsync(
        GetApiContractQuery query,
        CancellationToken cancellationToken = default);
}
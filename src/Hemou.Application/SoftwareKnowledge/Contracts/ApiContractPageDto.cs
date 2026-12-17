namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record ApiContractPageDto(
    IReadOnlyList<ApiContractSummaryDto> Items,
    int TotalCount,
    int Page,
    int PageSize);
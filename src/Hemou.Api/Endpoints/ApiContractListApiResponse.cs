namespace Hemou.Api.Endpoints;

internal sealed record ApiContractListApiResponse(
    IReadOnlyList<ApiContractSummaryApiResponse> Items,
    int TotalCount,
    int Page,
    int PageSize);
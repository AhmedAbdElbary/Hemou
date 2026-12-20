using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.SoftwareKnowledge;

public sealed class ListApiContractsHandler(IApiContractReadStore readStore)
    : IQueryHandler<ListApiContractsQuery, Result<ApiContractPageDto>>
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 100;

    public async ValueTask<Result<ApiContractPageDto>> Handle(
        ListApiContractsQuery query,
        CancellationToken cancellationToken)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = query.PageSize <= 0 ? DefaultPageSize : Math.Min(query.PageSize, MaxPageSize);

        if (query.CallerPrincipals.Count == 0)
            return Result.Success(new ApiContractPageDto([], 0, page, pageSize));

        var result = await readStore.ListAsync(
            query with
            {
                Page = page,
                PageSize = pageSize,
                Kind = string.IsNullOrWhiteSpace(query.Kind) ? null : query.Kind.Trim(),
                Path = string.IsNullOrWhiteSpace(query.Path) ? null : query.Path.Trim()
            },
            cancellationToken);

        return Result.Success(result);
    }
}
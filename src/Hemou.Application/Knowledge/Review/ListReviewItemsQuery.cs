using Hemou.Application.Knowledge.Queries;
using Mediator;

namespace Hemou.Application.Knowledge.Review;

public sealed record ListReviewItemsQuery(
    int Page,
    int PageSize,
    string? Status,
    IReadOnlyCollection<string> CallerPrincipals) : IQuery<PagedResult<ReviewItemDto>>;

using Mediator;

namespace Hemou.Application.Knowledge.Queries;

public sealed record ListDocumentsQuery(
    int Page,
    int PageSize,
    string? SortBy,
    string? SortDirection,
    string? Source,
    string? Status,
    string? Level,
    string? Search,
    IReadOnlyCollection<string> CallerPrincipals) : IQuery<PagedResult<DocumentSummaryDto>>;

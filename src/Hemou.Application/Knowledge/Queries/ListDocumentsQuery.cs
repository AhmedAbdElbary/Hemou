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
    IReadOnlyCollection<string> CallerPrincipals,
    string? DocumentType = null,
    string? RevisionFilter = null,
    string? MetadataKey = null,
    string? MetadataValue = null) : IQuery<PagedResult<DocumentSummaryDto>>;

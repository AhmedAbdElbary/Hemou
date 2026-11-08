using Mediator;

namespace Hemou.Application.Knowledge.Queries;

public sealed record ListIngestionJobsQuery(
    int Page,
    int PageSize,
    string? Source) : IQuery<PagedResult<IngestionJobDto>>;

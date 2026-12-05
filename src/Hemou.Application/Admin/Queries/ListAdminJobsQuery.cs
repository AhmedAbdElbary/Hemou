using Mediator;

namespace Hemou.Application.Admin.Queries;

public sealed record ListAdminJobsQuery(string? Status, string? Source, int Limit, int Offset)
    : IQuery<AdminJobsPageDto>;

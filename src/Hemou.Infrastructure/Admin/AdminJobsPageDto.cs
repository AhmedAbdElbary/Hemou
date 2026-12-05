namespace Hemou.Infrastructure.Admin;

public sealed record AdminJobsPageDto(
    IReadOnlyList<AdminJobDto> Items,
    int TotalCount);

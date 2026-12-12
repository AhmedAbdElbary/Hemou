namespace Hemou.Application.Admin;

public sealed record AdminJobsPageDto(
    IReadOnlyList<AdminJobDto> Items,
    int TotalCount);

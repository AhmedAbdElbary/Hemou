namespace Hemou.Infrastructure.Admin;

public sealed record AdminReprocessRequest(string? Source, bool OnlyOutdated = true);

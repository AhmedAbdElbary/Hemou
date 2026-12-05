namespace Hemou.Application.Admin;

public sealed record AdminReprocessRequest(string? Source, bool OnlyOutdated = true);

namespace Hemou.Application.Admin;

public sealed record AdminReprocessResponse(IReadOnlyList<Guid> QueuedJobIds);

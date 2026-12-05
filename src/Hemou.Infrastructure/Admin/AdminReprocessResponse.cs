namespace Hemou.Infrastructure.Admin;

public sealed record AdminReprocessResponse(IReadOnlyList<Guid> QueuedJobIds);

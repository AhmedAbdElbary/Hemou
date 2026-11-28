using Mediator;

namespace Hemou.Application.Audit;

public sealed record ListAuditEntriesQuery(AuditFilter Filter) : IQuery<IReadOnlyList<AuditEntryDto>>;

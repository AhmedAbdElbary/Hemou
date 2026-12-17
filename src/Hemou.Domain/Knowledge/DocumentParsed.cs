using Hemou.SharedKernel;

namespace Hemou.Domain.Knowledge;

public sealed record DocumentParsed(
    Guid DocumentId,
    string ParserName,
    string ParserVersion,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;

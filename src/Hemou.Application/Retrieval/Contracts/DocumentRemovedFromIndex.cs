using Mediator;

namespace Hemou.Application.Retrieval.Contracts;

public sealed record DocumentRemovedFromIndex(
    Guid DocumentId,
    DateTimeOffset OccurredAtUtc) : INotification;

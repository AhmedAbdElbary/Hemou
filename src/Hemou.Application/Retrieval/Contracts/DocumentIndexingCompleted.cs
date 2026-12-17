using Mediator;

namespace Hemou.Application.Retrieval.Contracts;

public sealed record DocumentIndexingCompleted(
    Guid DocumentId,
    int ChunkCount,
    string IndexProfile,
    DateTimeOffset OccurredAtUtc) : INotification;

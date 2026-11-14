namespace Hemou.Application.Retrieval.Contracts;

public sealed record DocumentChunkDto(
    Guid Id,
    int Ordinal,
    string Content,
    string LocatorJson,
    string DocumentType,
    bool IsCurrentRevision,
    int TokenCount,
    DateTimeOffset CreatedAtUtc);

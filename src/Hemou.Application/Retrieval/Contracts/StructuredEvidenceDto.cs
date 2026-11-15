namespace Hemou.Application.Retrieval.Contracts;

public sealed record StructuredEvidenceDto(
    Guid ChunkId,
    Guid DocumentId,
    int Ordinal,
    string Content,
    ChunkLocatorDto Locator);

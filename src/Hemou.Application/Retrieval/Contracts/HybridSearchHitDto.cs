namespace Hemou.Application.Retrieval.Contracts;

public sealed record HybridSearchHitDto(
    Guid ChunkId,
    Guid DocumentId,
    int Ordinal,
    string Content,
    ChunkLocatorDto Locator,
    string Title,
    string DocumentType,
    string? RevisionLabel,
    bool IsCurrentRevision,
    string Source,
    double? VectorScore,
    double? FtsScore,
    double RrfScore,
    double? RerankerScore,
    CodeChunkLocatorDto? CodeLocator = null,
    string IndexProfile = "docs",
    ApiChunkLocatorDto? ApiLocator = null);

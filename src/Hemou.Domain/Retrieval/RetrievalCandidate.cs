namespace Hemou.Domain.Retrieval;

public sealed record RetrievalCandidate(
    Guid ChunkId,
    Guid DocumentId,
    int Ordinal,
    string Content,
    ChunkLocator Locator,
    string Title,
    string DocumentType,
    string? RevisionLabel,
    bool IsCurrentRevision,
    string Source,
    double? VectorScore,
    double? FtsScore,
    double RrfScore = 0.0,
    double? RerankerScore = null,
    CodeChunkLocator? CodeLocator = null,
    string IndexProfile = "docs",
    ApiChunkLocator? ApiLocator = null);

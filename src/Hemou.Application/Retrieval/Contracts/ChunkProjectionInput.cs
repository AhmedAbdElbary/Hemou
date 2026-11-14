namespace Hemou.Application.Retrieval.Contracts;

public sealed record ChunkProjectionInput(
    int Ordinal,
    string Content,
    float[] Embedding,
    int TokenCount,
    ChunkLocatorDto Locator,
    string DocumentType = "Generic",
    bool IsCurrentRevision = true);

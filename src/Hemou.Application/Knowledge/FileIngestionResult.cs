namespace Hemou.Application.Knowledge;

public sealed record FileIngestionResult(
    FileIngestionOutcome Outcome,
    int EmbeddingCalls,
    Guid? DocumentId = null,
    int ChunkCount = 0,
    string? IndexProfile = null);

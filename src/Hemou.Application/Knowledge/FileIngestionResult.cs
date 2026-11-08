namespace Hemou.Application.Knowledge;

public sealed record FileIngestionResult(
    FileIngestionOutcome Outcome,
    int EmbeddingCalls);

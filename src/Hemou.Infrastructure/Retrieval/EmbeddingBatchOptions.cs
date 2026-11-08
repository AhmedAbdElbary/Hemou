using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Retrieval;

public sealed class EmbeddingBatchOptions
{
    public const string SectionName = "Hemou:Ingestion";

    [Range(1, 512)]
    public int EmbeddingBatchSize { get; init; } = 16;
}

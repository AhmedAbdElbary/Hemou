using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Retrieval;

public sealed class RetrievalOptions
{
    public const string SectionName = "Hemou:Retrieval";

    [Range(1, 2000)]
    public int HnswEfSearch { get; init; } = 64;

    [Range(1, 1000000)]
    public int HnswIterativeScanMaxTuples { get; init; } = 20000;
}

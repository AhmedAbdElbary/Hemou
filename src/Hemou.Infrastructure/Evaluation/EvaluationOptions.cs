using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Evaluation;

public sealed class EvaluationOptions
{
    public const string SectionName = "Hemou:Evaluation";

    public string DatasetPath { get; set; } = "eval/golden-dataset.json";
    public string FrozenEmbeddingsPath { get; set; } = "eval/fixtures/frozen-embeddings.json";
    public string DatasetVersion { get; set; } = "1.0.0";

    [Range(1, 100)]
    public int RetrievalTopK { get; set; } = 10;

    [Range(0.0, 1.0)]
    public double MinFaithfulness { get; set; } = 0.85;

    [Range(0.0, 1.0)]
    public double MinCitationPrecision { get; set; } = 0.90;

    [Range(0.0, 1.0)]
    public double MinRecallAt10 { get; set; } = 0.85;

    [Range(0.0, 1.0)]
    public double MinFieldAccuracy { get; set; } = 0.95;

    [Range(0.1, 120.0)]
    public double MaxCpuP95TtftSeconds { get; set; } = 8.0;

    [Range(0.0, 1.0)]
    public double MinMrr { get; set; } = 0.70;

    [Range(0.0, 1.0)]
    public double MinAbstentionAccuracy { get; set; } = 0.90;

    [Range(0.0, 1.0)]
    public double MinContextPrecision { get; set; } = 0.75;

    [Range(0.0, 1.0)]
    public double MinContextRecall { get; set; } = 0.85;
}

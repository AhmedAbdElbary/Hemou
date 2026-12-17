namespace Hemou.Domain.Evaluation;

public sealed record EvalBaseline(
    double MinFaithfulness = 0.85,
    double MinCitationPrecision = 0.90,
    double MinRecallAt10 = 0.85,
    double MinFieldAccuracy = 0.95,
    double MaxCpuP95TtftSeconds = 8.0,
    double MinMrr = 0.70,
    double MinAbstentionAccuracy = 0.90,
    double MinContextPrecision = 0.75,
    double MinContextRecall = 0.85);

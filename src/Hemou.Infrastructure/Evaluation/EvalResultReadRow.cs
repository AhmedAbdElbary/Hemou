namespace Hemou.Infrastructure.Evaluation;

public sealed class EvalResultReadRow
{
    public Guid Id { get; init; }
    public string QuestionId { get; init; } = string.Empty;
    public string MetricsJson { get; init; } = "{}";
    public bool Passed { get; init; }
}

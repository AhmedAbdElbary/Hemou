namespace Hemou.Domain.Evaluation;

public sealed class EvalResult
{
    private EvalResult()
    {
        QuestionId = string.Empty;
        MetricsJson = "{}";
    }

    public EvalResult(
        Guid id,
        EvalRunId evalRunId,
        string questionId,
        string metricsJson,
        bool passed)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("EvalResult ID cannot be empty.", nameof(id));
        if (evalRunId.Value == Guid.Empty)
            throw new ArgumentException("EvalRunId cannot be empty.", nameof(evalRunId));
        if (string.IsNullOrWhiteSpace(questionId))
            throw new ArgumentException("QuestionId is required.", nameof(questionId));

        Id = id;
        EvalRunId = evalRunId;
        QuestionId = questionId;
        MetricsJson = string.IsNullOrWhiteSpace(metricsJson) ? "{}" : metricsJson;
        Passed = passed;
    }

    public Guid Id { get; private set; }
    public EvalRunId EvalRunId { get; private set; }
    public string QuestionId { get; private set; }
    public string MetricsJson { get; private set; }
    public bool Passed { get; private set; }
}

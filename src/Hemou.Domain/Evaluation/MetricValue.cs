namespace Hemou.Domain.Evaluation;

public sealed record MetricValue
{
    public MetricValue(
        string name,
        double? value,
        double? threshold,
        MetricOutcome outcome,
        string? note = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Metric name is required.", nameof(name));

        if (!value.HasValue && outcome == MetricOutcome.Passed)
            throw new InvalidOperationException($"Unmeasured metric '{name}' can never be reported as Passed.");

        Name = name;
        Value = value;
        Threshold = threshold;
        Outcome = outcome;
        Note = note;
    }

    public string Name { get; }
    public double? Value { get; }
    public double? Threshold { get; }
    public MetricOutcome Outcome { get; }
    public string? Note { get; }
}

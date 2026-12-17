using System.Text.Json;
using Hemou.SharedKernel;

namespace Hemou.Domain.Evaluation;

public sealed class EvalRun : AggregateRoot<EvalRunId>
{
    private readonly List<EvalResult> _results = [];

    private EvalRun()
        : base(new EvalRunId(Guid.Empty))
    {
        DatasetVersion = string.Empty;
        ModelName = string.Empty;
        PromptVersion = string.Empty;
        IndexVersion = string.Empty;
        MetricsJson = "{}";
    }

    private EvalRun(
        EvalRunId id,
        DateTimeOffset runAtUtc,
        EvalMode mode,
        string datasetVersion,
        string modelName,
        string promptVersion,
        string indexVersion)
        : base(id)
    {
        RunAtUtc = runAtUtc;
        Mode = mode;
        DatasetVersion = datasetVersion;
        ModelName = modelName;
        PromptVersion = promptVersion;
        IndexVersion = indexVersion;
        MetricsJson = "{\"Metrics\":[]}";
        Status = EvalRunStatus.Running;
        RegressionDetected = false;
    }

    public DateTimeOffset RunAtUtc { get; private set; }
    public EvalMode Mode { get; private set; }
    public string DatasetVersion { get; private set; }
    public string ModelName { get; private set; }
    public string PromptVersion { get; private set; }
    public string IndexVersion { get; private set; }
    public string MetricsJson { get; private set; }
    public EvalRunStatus Status { get; private set; }
    public bool RegressionDetected { get; private set; }
    public IReadOnlyList<EvalResult> Results => _results;

    public static EvalRun Start(
        EvalRunId id,
        DateTimeOffset runAtUtc,
        EvalMode mode,
        string datasetVersion,
        string modelName,
        string promptVersion,
        string indexVersion)
    {
        if (id.Value == Guid.Empty)
            throw new ArgumentException("EvalRunId cannot be empty.", nameof(id));
        if (string.IsNullOrWhiteSpace(datasetVersion))
            throw new ArgumentException("DatasetVersion is required.", nameof(datasetVersion));
        if (string.IsNullOrWhiteSpace(modelName))
            throw new ArgumentException("ModelName is required.", nameof(modelName));

        return new EvalRun(
            id,
            runAtUtc.ToUniversalTime(),
            mode,
            datasetVersion.Trim(),
            modelName.Trim(),
            string.IsNullOrWhiteSpace(promptVersion) ? "v1" : promptVersion.Trim(),
            string.IsNullOrWhiteSpace(indexVersion) ? "v1" : indexVersion.Trim());
    }

    public void Complete(
        EvalMetrics metrics,
        IReadOnlyList<EvalResult> results,
        DateTimeOffset completedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        ArgumentNullException.ThrowIfNull(results);

        if (Status != EvalRunStatus.Running)
            throw new InvalidOperationException($"EvalRun '{Id}' is already finalized ({Status}).");

        _results.Clear();
        _results.AddRange(results);

        MetricsJson = JsonSerializer.Serialize(metrics);
        var failedMetrics = metrics.Metrics
            .Where(m => m.Outcome == MetricOutcome.Failed)
            .Select(m => m.Name)
            .ToArray();

        RegressionDetected = failedMetrics.Length > 0;
        Status = EvalRunStatus.Completed;

        var utc = completedAtUtc.ToUniversalTime();
        RaiseDomainEvent(new EvalRunCompleted(Id.Value, Mode, RegressionDetected, utc));
        if (RegressionDetected)
            RaiseDomainEvent(new EvalRegressionDetected(Id.Value, failedMetrics, utc));
    }

    public void MarkFailed()
    {
        if (Status != EvalRunStatus.Running)
            throw new InvalidOperationException($"EvalRun '{Id}' is already finalized ({Status}).");

        Status = EvalRunStatus.Failed;
    }
}

using Hemou.Domain.Evaluation;

namespace Hemou.Domain.Tests;

public sealed class EvalMetricsTests
{
    [Fact]
    public void MetricValue_ThrowsIfUnmeasuredIsMarkedPassed()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new MetricValue("faithfulness", null, 0.85, MetricOutcome.Passed));
    }

    [Fact]
    public void MetricFormulas_ComputeExpectedValues()
    {
        var retrieved = new[] { "doc1#0", "doc2#1", "doc3#0", "doc4#0" };
        var expected = new[] { "doc2#1", "doc4#0" };

        Assert.Equal(1.0, EvalMetrics.ComputeRecallAtK(retrieved, expected, 10), 6);
        Assert.Equal(0.5, EvalMetrics.ComputeRecallAtK(retrieved, expected, 2), 6);
        Assert.Equal(0.5, EvalMetrics.ComputeMrr(retrieved, expected), 6);
        Assert.Equal(0.5, EvalMetrics.ComputeContextPrecision(retrieved, expected, 4), 6);
        Assert.Equal(1.0, EvalMetrics.ComputeContextRecall(retrieved, expected, 4), 6);
        Assert.Equal(0.5, EvalMetrics.ComputeCitationPrecision(["doc2#1", "doc9#9"], ["doc2#1"]), 6);
        Assert.Equal(0.75, EvalMetrics.ComputeAbstentionAccuracy([(true, true), (false, false), (true, false), (false, false)]), 6);
    }

    [Fact]
    public void EvalRun_Complete_RaisesRegressionDetectedOnFailedMetric_AndPreventsDoubleComplete()
    {
        var run = EvalRun.Start(
            EvalRunId.New(),
            DateTimeOffset.UtcNow,
            EvalMode.Smoke,
            "1.0.0",
            "frozen-smoke",
            "v1",
            "docs-v1");

        var metrics = new EvalMetrics([
            new MetricValue("recall_at_10", 0.50, 0.85, MetricOutcome.Failed),
            new MetricValue("faithfulness", null, 0.85, MetricOutcome.Unmeasured)
        ]);

        run.Complete(metrics, [new EvalResult(Guid.NewGuid(), run.Id, "q-001", "{}", false)], DateTimeOffset.UtcNow);

        Assert.Equal(EvalRunStatus.Completed, run.Status);
        Assert.True(run.RegressionDetected);
        Assert.Contains(run.DomainEvents, e => e is EvalRunCompleted);
        Assert.Contains(run.DomainEvents, e => e is EvalRegressionDetected);

        Assert.Throws<InvalidOperationException>(() =>
            run.Complete(metrics, [], DateTimeOffset.UtcNow));
    }
}

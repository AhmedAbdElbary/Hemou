using Hemou.SharedKernel;

namespace Hemou.Domain.Evaluation;

public sealed record EvalRegressionDetected(
    Guid EvalRunId,
    IReadOnlyList<string> RegressedMetrics,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;

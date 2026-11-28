using Hemou.SharedKernel;

namespace Hemou.Domain.Evaluation;

public sealed record EvalRunCompleted(
    Guid EvalRunId,
    EvalMode Mode,
    bool RegressionDetected,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;

using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Evaluation;

public sealed class CompareEvalRunsQueryHandler(IEvalReadStore readStore)
    : IQueryHandler<CompareEvalRunsQuery, Result<EvalComparisonDto>>
{
    public async ValueTask<Result<EvalComparisonDto>> Handle(
        CompareEvalRunsQuery query,
        CancellationToken cancellationToken)
    {
        var baseline = await readStore.GetRunAsync(query.BaselineRunId, cancellationToken);
        if (baseline is null)
            return Result.Failure<EvalComparisonDto>(new DomainError("Evaluation.BaselineNotFound", "Baseline eval run was not found."));

        var candidate = await readStore.GetRunAsync(query.CandidateRunId, cancellationToken);
        if (candidate is null)
            return Result.Failure<EvalComparisonDto>(new DomainError("Evaluation.CandidateNotFound", "Candidate eval run was not found."));

        var baselineByName = baseline.Summary.Metrics.ToDictionary(m => m.Name, StringComparer.OrdinalIgnoreCase);
        var deltas = candidate.Summary.Metrics.Select(c =>
        {
            baselineByName.TryGetValue(c.Name, out var b);
            double? delta = b?.Value is not null && c.Value is not null
                ? Math.Round(c.Value.Value - b.Value.Value, 6)
                : null;

            return new MetricDeltaDto(
                c.Name,
                b?.Value,
                c.Value,
                delta,
                b?.Outcome ?? "Unmeasured",
                c.Outcome);
        }).ToArray();

        return Result.Success(new EvalComparisonDto(baseline.Summary, candidate.Summary, deltas));
    }
}

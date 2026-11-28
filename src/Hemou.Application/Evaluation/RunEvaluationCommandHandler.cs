using System.Text.Json;
using Hemou.Domain.Evaluation;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Evaluation;

public sealed class RunEvaluationCommandHandler(
    IEvaluationRunner runner,
    IEvalRunRepository repository)
    : ICommandHandler<RunEvaluationCommand, Result<EvalRunSummaryDto>>
{
    public async ValueTask<Result<EvalRunSummaryDto>> Handle(
        RunEvaluationCommand command,
        CancellationToken cancellationToken)
    {
        var run = await runner.ExecuteAsync(command.Mode, command.DatasetPathOverride, cancellationToken);
        repository.Add(run);

        var parsed = JsonSerializer.Deserialize<EvalMetrics>(run.MetricsJson);
        var metrics = (parsed?.Metrics ?? [])
            .Select(m => new EvalMetricDto(m.Name, m.Value, m.Threshold, m.Outcome.ToString(), m.Note))
            .ToArray();

        return Result.Success(new EvalRunSummaryDto(
            run.Id.Value,
            run.RunAtUtc,
            run.Mode.ToString(),
            run.DatasetVersion,
            run.ModelName,
            run.PromptVersion,
            run.IndexVersion,
            run.Status.ToString(),
            run.RegressionDetected,
            metrics));
    }
}

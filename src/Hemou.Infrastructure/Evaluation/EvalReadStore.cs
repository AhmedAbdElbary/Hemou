using System.Text.Json;
using Dapper;
using Hemou.Application.Evaluation;
using Hemou.Domain.Evaluation;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.Evaluation;

public sealed class EvalReadStore(IDbConnectionFactory connectionFactory) : IEvalReadStore
{
    public async Task<IReadOnlyList<EvalRunSummaryDto>> ListRunsAsync(
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        const string sql = """
            SELECT
                id AS Id,
                run_at AS RunAtUtc,
                mode AS Mode,
                dataset_version AS DatasetVersion,
                model_name AS ModelName,
                prompt_version AS PromptVersion,
                index_version AS IndexVersion,
                metrics_json::text AS MetricsJson,
                status AS Status,
                regression_detected AS RegressionDetected
            FROM evaluation.eval_runs
            ORDER BY run_at DESC
            LIMIT @Limit;
            """;

        var rows = await conn.QueryAsync<EvalRunReadRow>(new CommandDefinition(
            sql,
            new { Limit = Math.Clamp(limit, 1, 200) },
            cancellationToken: cancellationToken));

        return rows.Select(MapSummary).ToArray();
    }

    public async Task<EvalRunDetailDto?> GetRunAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        const string runSql = """
            SELECT
                id AS Id,
                run_at AS RunAtUtc,
                mode AS Mode,
                dataset_version AS DatasetVersion,
                model_name AS ModelName,
                prompt_version AS PromptVersion,
                index_version AS IndexVersion,
                metrics_json::text AS MetricsJson,
                status AS Status,
                regression_detected AS RegressionDetected
            FROM evaluation.eval_runs
            WHERE id = @Id;
            """;

        var row = await conn.QuerySingleOrDefaultAsync<EvalRunReadRow>(new CommandDefinition(
            runSql,
            new { Id = id },
            cancellationToken: cancellationToken));

        if (row is null)
            return null;

        const string resultsSql = """
            SELECT
                id AS Id,
                question_id AS QuestionId,
                metrics_json::text AS MetricsJson,
                passed AS Passed
            FROM evaluation.eval_results
            WHERE eval_run_id = @Id
            ORDER BY question_id ASC;
            """;

        var resultRows = await conn.QueryAsync<EvalResultReadRow>(new CommandDefinition(
            resultsSql,
            new { Id = id },
            cancellationToken: cancellationToken));

        var results = resultRows
            .Select(r => new EvalResultDto(r.Id, r.QuestionId, r.MetricsJson, r.Passed))
            .ToArray();

        return new EvalRunDetailDto(MapSummary(row), results);
    }

    private static EvalRunSummaryDto MapSummary(EvalRunReadRow row)
    {
        var parsed = JsonSerializer.Deserialize<EvalMetrics>(row.MetricsJson);
        var metrics = (parsed?.Metrics ?? [])
            .Select(m => new EvalMetricDto(m.Name, m.Value, m.Threshold, m.Outcome.ToString(), m.Note))
            .ToArray();

        return new EvalRunSummaryDto(
            row.Id,
            row.RunAtUtc,
            row.Mode,
            row.DatasetVersion,
            row.ModelName,
            row.PromptVersion,
            row.IndexVersion,
            row.Status,
            row.RegressionDetected,
            metrics);
    }
}

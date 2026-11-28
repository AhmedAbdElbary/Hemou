using Hemou.Application.Evaluation;
using Hemou.Domain.Evaluation;
using Hemou.Infrastructure.Identity;
using Mediator;

namespace Hemou.Api.Endpoints;

public static class EvaluationEndpoints
{
    public static void MapEvaluationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/eval")
            .RequireAuthorization(HemouAuthorizationPolicies.RequireAdmin);

        group.MapPost("/runs", async (
            string? mode,
            IMediator mediator,
            CancellationToken ct) =>
        {
            var evalMode = string.Equals(mode, "full", StringComparison.OrdinalIgnoreCase)
                ? EvalMode.Full
                : EvalMode.Smoke;

            var result = await mediator.Send(new RunEvaluationCommand(evalMode), ct);
            return result.IsFailure
                ? Results.BadRequest(new { error = result.Error.Message })
                : Results.Ok(result.Value);
        });

        group.MapGet("/runs", async (
            int? limit,
            IMediator mediator,
            CancellationToken ct) =>
        {
            var runs = await mediator.Send(new ListEvalRunsQuery(limit ?? 50), ct);
            return Results.Ok(runs);
        });

        group.MapGet("/runs/compare", async (
            Guid baselineId,
            Guid candidateId,
            IMediator mediator,
            CancellationToken ct) =>
        {
            var result = await mediator.Send(new CompareEvalRunsQuery(baselineId, candidateId), ct);
            return result.IsFailure
                ? Results.NotFound(new { error = result.Error.Message })
                : Results.Ok(result.Value);
        });
    }
}

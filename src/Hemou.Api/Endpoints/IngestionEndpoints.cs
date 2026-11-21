using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Queries;
using Hemou.Infrastructure.Identity;
using Mediator;

namespace Hemou.Api.Endpoints;

public static class IngestionEndpoints
{
    public static void MapIngestionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/ingestion/jobs");

        group.MapPost(string.Empty, async (
            StartIngestionJobRequest request,
            IMediator mediator,
            CancellationToken ct) =>
        {
            var result = await mediator.Send(new StartIngestionJobCommand(request.Source), ct);
            if (result.IsFailure)
            {
                return result.Error.Code switch
                {
                    "ingestion.conflict" => Results.Problem(
                        detail: result.Error.Message,
                        statusCode: StatusCodes.Status409Conflict),
                    "ingestion.unknown_source" => Results.Problem(
                        detail: result.Error.Message,
                        statusCode: StatusCodes.Status400BadRequest),
                    _ => Results.Problem(
                        detail: result.Error.Message,
                        statusCode: StatusCodes.Status400BadRequest)
                };
            }

            return Results.Accepted($"/api/ingestion/jobs/{result.Value}", new { id = result.Value });
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireAdmin);

        group.MapGet(string.Empty, async (
            IMediator mediator,
            int page = 1,
            int pageSize = 20,
            string? source = null,
            CancellationToken ct = default) =>
        {
            var result = await mediator.Send(new ListIngestionJobsQuery(page, pageSize, source), ct);
            return Results.Ok(result);
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireAdmin);

        group.MapGet("/{id:guid}", async (
            Guid id,
            IMediator mediator,
            CancellationToken ct) =>
        {
            var job = await mediator.Send(new GetIngestionJobQuery(id), ct);
            return job is null ? Results.NotFound() : Results.Ok(job);
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireReader);
    }
}

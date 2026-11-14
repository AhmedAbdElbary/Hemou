using Hemou.Application.Common;
using Hemou.Application.Knowledge.Review;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Hemou.SharedKernel;
using Mediator;
using Microsoft.Extensions.Options;

namespace Hemou.Api.Endpoints;

public static class ReviewEndpoints
{
    public static void MapReviewEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/review/items");

        group.MapGet(string.Empty, async (
            IMediator mediator,
            IOptions<IngestionOptions> ingestionOptions,
            int page = 1,
            int pageSize = 20,
            string? status = null,
            CancellationToken ct = default) =>
        {
            var principals = ingestionOptions.Value.DevelopmentPrincipals;
            var result = await mediator.Send(new ListReviewItemsQuery(page, pageSize, status, principals), ct);
            return Results.Ok(result);
        });

        group.MapPost("/{id:guid}/decision", async (
            Guid id,
            SubmitReviewDecisionRequest request,
            IMediator mediator,
            IOptions<IngestionOptions> ingestionOptions,
            CancellationToken ct) =>
        {
            var principals = ingestionOptions.Value.DevelopmentPrincipals;
            var reviewer = ResolveReviewerPrincipal(principals);

            try
            {
                var result = await mediator.Send(
                    new SubmitReviewDecisionCommand(
                        id,
                        request.Decision,
                        reviewer,
                        request.CorrectedValue,
                        request.DecisionNote,
                        request.FieldName,
                        principals),
                    ct);

                if (result.IsFailure)
                {
                    return result.Error.Code switch
                    {
                        "ReviewItem.NotFound" => Results.NotFound(),
                        "ReviewItem.AlreadyResolved" => Results.Problem(detail: result.Error.Message, statusCode: StatusCodes.Status409Conflict),
                        _ => Results.Problem(detail: result.Error.Message, statusCode: StatusCodes.Status400BadRequest)
                    };
                }

                return Results.Ok(result.Value);
            }
            catch (CommandValidationException ex)
            {
                return Results.ValidationProblem(ex.Errors);
            }
        });
    }

    private static string ResolveReviewerPrincipal(IReadOnlyCollection<string> principals) =>
        principals.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p))?.Trim() ?? string.Empty;
}

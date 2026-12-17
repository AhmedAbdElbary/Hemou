using Hemou.Application.Common;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Knowledge.Review;
using Hemou.Infrastructure.Identity;
using Mediator;

namespace Hemou.Api.Endpoints;

public static class ReviewEndpoints
{
    public static void MapReviewEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/review/items")
            .RequireAuthorization(HemouAuthorizationPolicies.RequireDocumentController);

        group.MapGet(string.Empty, async (
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            int page = 1,
            int pageSize = 20,
            string? status = null,
            CancellationToken ct = default) =>
        {
            var principals = currentUserAccessor.GetRequiredUser().AllPrincipals.Select(p => p.ToString()).ToArray();
            var result = await mediator.Send(new ListReviewItemsQuery(page, pageSize, status, principals), ct);
            return Results.Ok(result);
        });

        group.MapPost("/{id:guid}/decision", async (
            Guid id,
            SubmitReviewDecisionRequest? request,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            if (request is null || request.Decision is null || !Enum.IsDefined(request.Decision.Value))
            {
                return Results.Problem(
                    title: "Bad Request",
                    detail: "A valid review decision is required.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var user = currentUserAccessor.GetRequiredUser();
            var principals = user.AllPrincipals.Select(p => p.ToString()).ToArray();
            var reviewer = user.UserPrincipal.ToString();

            try
            {
                var result = await mediator.Send(
                    new SubmitReviewDecisionCommand(
                        id,
                        request.Decision.Value,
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
}

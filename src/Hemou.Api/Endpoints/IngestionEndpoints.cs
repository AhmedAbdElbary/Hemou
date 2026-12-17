using Hemou.Application.Identity.Contracts;
using Hemou.Api.Middleware;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Queries;
using Hemou.Domain.Identity;
using Hemou.Infrastructure.Identity;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Hemou.Api.Endpoints;

public static class IngestionEndpoints
{
    private const long MultipartOverheadBytes = 65_536;

    public static void MapIngestionEndpoints(this IEndpointRouteBuilder app)
    {
        var maxUploadBytes = app.ServiceProvider.GetRequiredService<IOptions<IngestionOptions>>().Value.MaxUploadBytes;
        var requestBodyLimit = maxUploadBytes + MultipartOverheadBytes;

        app.MapPost("/api/ingestion/uploads", async (
            IFormFile file,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var user = currentUserAccessor.GetRequiredUser();
            await using var stream = file.OpenReadStream();

            var result = await mediator.Send(
                new UploadDocumentCommand(
                    file.FileName,
                    file.ContentType,
                    file.Length,
                    stream,
                    user.Subject),
                ct);

            if (result.IsFailure)
            {
                return result.Error.Code switch
                {
                    "ingestion.upload_too_large" => Results.Problem(
                        detail: result.Error.Message,
                        statusCode: StatusCodes.Status413PayloadTooLarge),
                    "ingestion.upload_spoofed_extension" or "ingestion.upload_unsupported_format" => Results.Problem(
                        detail: result.Error.Message,
                        statusCode: StatusCodes.Status415UnsupportedMediaType),
                    _ => Results.Problem(
                        detail: result.Error.Message,
                        statusCode: StatusCodes.Status400BadRequest)
                };
            }

            return Results.Accepted($"/api/ingestion/jobs/{result.Value.JobId}", result.Value);
        })
        .RequireAuthorization(HemouAuthorizationPolicies.RequireDocumentController)
        .RequireRateLimiting(SecurityRateLimitingServiceRegistration.UploadPolicyName)
        .DisableAntiforgery()
        .WithMetadata(new RequestSizeLimitAttribute(requestBodyLimit))
        .WithMetadata(new RequestFormLimitsAttribute { MultipartBodyLengthLimit = requestBodyLimit });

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
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var user = currentUserAccessor.GetRequiredUser();
            var job = await mediator.Send(new GetIngestionJobQuery(id), ct);
            if (job is null)
            {
                return user.HasRole(HemouRole.Admin) ? Results.NotFound() : Results.Forbid();
            }

            if (!user.HasRole(HemouRole.Admin) &&
                !string.Equals(job.CreatedBy, user.Subject, StringComparison.Ordinal))
            {
                return Results.Forbid();
            }

            return Results.Ok(job);
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireReader);
    }
}

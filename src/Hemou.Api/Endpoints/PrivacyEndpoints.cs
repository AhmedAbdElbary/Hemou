using System.Text;
using Hemou.Application.Identity.Privacy;
using Hemou.Domain.Identity;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Api.Endpoints;

public static class PrivacyEndpoints
{
    public static void MapPrivacyEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/privacy/data-subject-requests")
            .RequireAuthorization();

        group.MapPost("", async (
            CreateDataSubjectRequestBody body,
            IMediator mediator,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(body.Type) ||
                int.TryParse(body.Type, out _) ||
                !Enum.TryParse<DataSubjectRequestType>(body.Type.Trim(), ignoreCase: true, out var requestType))
            {
                return Results.Problem(
                    detail: "Invalid DSR type. Allowed values: Export, Delete.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            Result<DataSubjectRequestDto> result = requestType == DataSubjectRequestType.Export
                ? await mediator.Send(new ExportUserDataCommand(body.SubjectId, body.Reason), ct)
                : await mediator.Send(new DeleteUserDataCommand(body.SubjectId, body.Reason, body.SubjectAliases), ct);

            if (result.IsFailure)
                return MapFailure(result.Error);

            var response = ToResponse(result.Value);
            return Results.Accepted($"/api/privacy/data-subject-requests/{response.Id:D}", response);
        });

        group.MapGet("", async (
            string? subjectId,
            IMediator mediator,
            CancellationToken ct) =>
        {
            var result = await mediator.Send(new ListDataSubjectRequestsQuery(subjectId), ct);
            if (result.IsFailure)
                return MapFailure(result.Error);

            return Results.Ok(result.Value.Select(ToResponse).ToArray());
        });

        group.MapGet("/{id:guid}", async (
            Guid id,
            IMediator mediator,
            CancellationToken ct) =>
        {
            var result = await mediator.Send(new GetDataSubjectRequestQuery(id), ct);
            if (result.IsFailure)
                return MapFailure(result.Error);

            return Results.Ok(ToResponse(result.Value));
        });

        group.MapGet("/{id:guid}/export", async (
            Guid id,
            IMediator mediator,
            CancellationToken ct) =>
        {
            var result = await mediator.Send(new DownloadDataSubjectExportQuery(id), ct);
            if (result.IsFailure)
                return MapFailure(result.Error);

            return Results.File(
                Encoding.UTF8.GetBytes(result.Value.JsonContent),
                result.Value.ContentType,
                result.Value.FileName);
        });
    }

    private static IResult MapFailure(DomainError error) =>
        error.Code switch
        {
            "privacy.unauthorized" => Results.Unauthorized(),
            "privacy.forbidden" => Results.Forbid(),
            "privacy.not_found" => Results.NotFound(),
            "privacy.export_not_ready" => Results.Problem(detail: error.Message, statusCode: StatusCodes.Status409Conflict),
            "privacy.export_expired" => Results.Problem(detail: error.Message, statusCode: StatusCodes.Status410Gone),
            _ => Results.Problem(detail: error.Message, statusCode: StatusCodes.Status400BadRequest)
        };

    private static DataSubjectRequestResponse ToResponse(DataSubjectRequestDto dto) =>
        new(
            dto.Id,
            dto.Type,
            dto.SubjectId,
            dto.Status,
            dto.RequestedBy,
            dto.RequestedAtUtc,
            dto.CompletedAtUtc,
            dto.FailureReason,
            dto.CompletedSteps);
}

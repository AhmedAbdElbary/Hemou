using Hemou.Application.Admin;
using Hemou.Application.Admin.Commands;
using Hemou.Application.Admin.Queries;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Knowledge;
using Hemou.Infrastructure.Identity;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Api.Endpoints;

public static class AdminEndpoints
{
    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/admin")
            .RequireAuthorization(HemouAuthorizationPolicies.RequireAdmin);

        group.MapGet("/sources", async (IMediator mediator, CancellationToken ct) =>
            Results.Ok(await mediator.Send(new ListAdminSourcesQuery(), ct)));

        group.MapPut("/sources/{name}", async (
            string name,
            AdminSourceDto request,
            IMediator mediator,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return ToHttpResult(await mediator.Send(new UpsertAdminSourceCommand(name, request, actor), ct));
        });

        group.MapPut("/sources/{name}/external-egress", async (
            string name,
            AdminSourceExternalEgressRequest request,
            IMediator mediator,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return ToHttpResult(await mediator.Send(new UpdateAdminSourceExternalEgressCommand(name, request, actor), ct));
        });

        group.MapGet("/jobs", async (
            string? status,
            string? source,
            int? limit,
            int? offset,
            IMediator mediator,
            CancellationToken ct) =>
            Results.Ok(await mediator.Send(new ListAdminJobsQuery(status, source, limit ?? 50, offset ?? 0), ct)));

        group.MapPost("/jobs/{id:guid}/retry", async (
            Guid id,
            IMediator mediator,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return ToHttpResult(await mediator.Send(new RetryAdminJobCommand(id, actor), ct));
        });

        group.MapGet("/formats", async (IMediator mediator, CancellationToken ct) =>
            Results.Ok(await mediator.Send(new ListAdminFormatsQuery(), ct)));

        group.MapPut("/formats/{name}", async (
            string name,
            AdminFormatDto request,
            IMediator mediator,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return ToHttpResult(await mediator.Send(new UpsertAdminFormatCommand(name, request, actor), ct));
        });

        group.MapGet("/document-types", async (IMediator mediator, CancellationToken ct) =>
            Results.Ok(await mediator.Send(new ListAdminDocumentTypesQuery(), ct)));

        group.MapPut("/document-types/{name}", async (
            string name,
            AdminDocumentTypeDto request,
            IMediator mediator,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return ToHttpResult(await mediator.Send(new UpsertAdminDocumentTypeCommand(name, request, actor), ct));
        });

        group.MapGet("/templates", async (IMediator mediator, CancellationToken ct) =>
            Results.Ok(await mediator.Send(new ListAdminTemplatesQuery(), ct)));

        group.MapPut("/templates/{id}", async (
            string id,
            AdminTemplateDto request,
            IMediator mediator,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return ToHttpResult(await mediator.Send(new UpsertAdminTemplateCommand(id, request, actor), ct));
        });

        group.MapGet("/index-profiles", async (IMediator mediator, CancellationToken ct) =>
            Results.Ok(await mediator.Send(new ListAdminIndexProfilesQuery(), ct)));

        group.MapPut("/index-profiles/{name}", async (
            string name,
            AdminIndexProfileDto request,
            IMediator mediator,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return ToHttpResult(await mediator.Send(new UpsertAdminIndexProfileCommand(name, request, actor), ct));
        });

        group.MapPut("/index-profiles/{name}/providers", async (
            string name,
            AdminIndexProfileProvidersRequest request,
            IMediator mediator,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return ToHttpResult(await mediator.Send(new BindIndexProfileProvidersCommand(name, request, actor), ct));
        });

        group.MapGet("/ai-providers", async (IMediator mediator, CancellationToken ct) =>
            Results.Ok(await mediator.Send(new ListAdminAiProvidersQuery(), ct)));

        group.MapPut("/ai-providers/{id}", async (
            string id,
            AdminAiProviderUpsertRequest request,
            IMediator mediator,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return ToHttpResult(await mediator.Send(new UpsertAdminAiProviderCommand(id, request, actor), ct));
        });

        group.MapPost("/ai-providers/{id}/test-connection", async (
            string id,
            IMediator mediator,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return ToHttpResult(await mediator.Send(new TestAdminAiProviderConnectionCommand(id, actor), ct));
        });

        group.MapGet("/settings", async (IMediator mediator, CancellationToken ct) =>
            Results.Ok(await mediator.Send(new GetAdminSettingsQuery(), ct)));

        group.MapPut("/settings", async (
            AdminSettingsDto request,
            IMediator mediator,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return ToHttpResult(await mediator.Send(new UpdateAdminSettingsCommand(request, actor), ct));
        });

        group.MapPost("/reprocess", async (
            AdminReprocessRequest request,
            IMediator mediator,
            CancellationToken ct) =>
        {
            var result = await mediator.Send(new ReprocessDocumentsCommand(request.Source, request.OnlyOutdated), ct);
            if (!result.IsSuccess)
                return Results.Problem(detail: result.Error.Message, statusCode: StatusCodes.Status400BadRequest);

            return Results.Accepted(value: new AdminReprocessResponse(result.Value));
        });

        group.MapGet("/access-review", async (
            string? format,
            IMediator mediator,
            CancellationToken ct) =>
        {
            AccessReviewExportFormat exportFormat;
            if (string.IsNullOrWhiteSpace(format) || string.Equals(format, "json", StringComparison.OrdinalIgnoreCase))
            {
                exportFormat = AccessReviewExportFormat.Json;
            }
            else if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
            {
                exportFormat = AccessReviewExportFormat.Csv;
            }
            else
            {
                return Results.BadRequest(new { error = "Unsupported export format. Allowed values: csv, json." });
            }

            var result = await mediator.Send(new GenerateAccessReviewReportQuery(exportFormat), ct);
            if (result.IsFailure)
            {
                return result.Error.Code switch
                {
                    "compliance.access_review_disabled" => Results.NotFound(),
                    "compliance.forbidden" => Results.Forbid(),
                    _ => Results.Problem(detail: result.Error.Message, statusCode: StatusCodes.Status400BadRequest)
                };
            }

            return Results.File(
                System.Text.Encoding.UTF8.GetBytes(result.Value.Content),
                result.Value.ContentType,
                result.Value.FileName);
        });
    }

    private static IResult ToHttpResult<T>(Result<T> result)
    {
        if (result.IsSuccess)
            return Results.Ok(result.Value);

        return result.Error.Code switch
        {
            "admin.job_not_found" or
            "admin.ai_provider_not_found" or
            "admin.index_profile_not_found" or
            "admin.source_not_found" => Results.Problem(detail: result.Error.Message, statusCode: StatusCodes.Status404NotFound),
            "admin.job_conflict" => Results.Problem(detail: result.Error.Message, statusCode: StatusCodes.Status409Conflict),
            _ => Results.ValidationProblem(new Dictionary<string, string[]> { [result.Error.Code] = [result.Error.Message] })
        };
    }
}

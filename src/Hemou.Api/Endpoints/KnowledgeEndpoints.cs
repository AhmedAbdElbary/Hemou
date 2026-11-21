using System.Net.Mime;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Queries;
using Hemou.Infrastructure.Identity;
using Mediator;
using Microsoft.Net.Http.Headers;

namespace Hemou.Api.Endpoints;

public static class KnowledgeEndpoints
{
    public static void MapKnowledgeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/knowledge/documents");

        group.MapPost("/reprocess", async (
            ReprocessDocumentsRequest request,
            IMediator mediator,
            CancellationToken ct) =>
        {
            var result = await mediator.Send(new ReprocessDocumentsCommand(request.Source, request.OnlyOutdated), ct);
            if (result.IsFailure)
            {
                return Results.Problem(
                    detail: result.Error.Message,
                    statusCode: StatusCodes.Status400BadRequest);
            }

            return Results.Accepted(value: new { jobIds = result.Value });
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireAdmin);

        group.MapPut("/{id:guid}/acl", async (
            Guid id,
            UpdateAclOverrideRequest request,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var user = currentUserAccessor.GetRequiredUser();
            var result = await mediator.Send(
                new UpdateDocumentAclOverrideCommand(id, request.AllowedPrincipals, user.Subject),
                ct);

            if (result.IsFailure)
            {
                return result.Error.Code switch
                {
                    "Document.NotFound" => Results.NotFound(),
                    _ => Results.Problem(detail: result.Error.Message, statusCode: StatusCodes.Status400BadRequest)
                };
            }

            return Results.NoContent();
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireAdmin);

        group.MapGet(string.Empty, async (
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            int page = 1,
            int pageSize = 20,
            string? sortBy = null,
            string? sortDirection = null,
            string? source = null,
            string? status = null,
            string? level = null,
            string? search = null,
            string? documentType = null,
            string? revision = null,
            string? metadataKey = null,
            string? metadataValue = null,
            CancellationToken ct = default) =>
        {
            var principals = GetCallerPrincipals(currentUserAccessor);
            var result = await mediator.Send(
                new ListDocumentsQuery(
                    page,
                    pageSize,
                    sortBy,
                    sortDirection,
                    source,
                    status,
                    level,
                    search,
                    principals,
                    documentType,
                    revision,
                    metadataKey,
                    metadataValue),
                ct);
            return Results.Ok(result);
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireReader);

        group.MapGet("/{id:guid}", async (
            Guid id,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var principals = GetCallerPrincipals(currentUserAccessor);
            var detail = await mediator.Send(new GetDocumentDetailQuery(id, principals), ct);
            return detail is null ? Results.NotFound() : Results.Ok(detail);
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireReader);

        group.MapGet("/{id:guid}/chunks", async (
            Guid id,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var principals = GetCallerPrincipals(currentUserAccessor);
            var chunks = await mediator.Send(new ListDocumentChunksQuery(id, principals), ct);
            return chunks is null ? Results.NotFound() : Results.Ok(chunks);
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireReader);

        group.MapGet("/{id:guid}/preview", async (
            Guid id,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var principals = GetCallerPrincipals(currentUserAccessor);
            var preview = await mediator.Send(new GetDocumentPreviewQuery(id, principals), ct);
            return preview is null ? Results.NotFound() : Results.Ok(preview);
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireReader);

        group.MapGet("/{id:guid}/download", async (
            Guid id,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            HttpContext httpContext,
            bool inline = false,
            CancellationToken ct = default) =>
        {
            var principals = GetCallerPrincipals(currentUserAccessor);
            var download = await mediator.Send(new DownloadDocumentQuery(id, principals), ct);
            if (download is null)
                return Results.NotFound();

            httpContext.Response.Headers.XContentTypeOptions = "nosniff";
            var contentDisposition = new ContentDispositionHeaderValue(inline ? "inline" : "attachment");
            contentDisposition.SetHttpFileName(SanitizeFileName(download.FileName));
            httpContext.Response.Headers.ContentDisposition = contentDisposition.ToString();

            return Results.Stream(
                download.Content,
                contentType: string.IsNullOrWhiteSpace(download.ContentType)
                    ? MediaTypeNames.Application.Octet
                    : download.ContentType);
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireReader);
    }

    private static string[] GetCallerPrincipals(ICurrentUserAccessor currentUserAccessor) =>
        currentUserAccessor.GetRequiredUser().AllPrincipals.Select(p => p.ToString()).ToArray();

    private static string SanitizeFileName(string fileName)
    {
        var nameOnly = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(nameOnly))
            return "document.bin";

        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(nameOnly.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "document.bin" : cleaned;
    }
}

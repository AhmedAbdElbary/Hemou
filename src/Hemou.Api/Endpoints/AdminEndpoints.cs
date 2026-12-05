using System.Text.RegularExpressions;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Identity;
using Hemou.Infrastructure.Admin;
using Mediator;

namespace Hemou.Api.Endpoints;

public static class AdminEndpoints
{
    private static readonly HashSet<string> AllowedProviders = new(StringComparer.Ordinal)
    {
        "Ollama", "AzureOpenAI", "OpenAI", "CopilotSdk"
    };

    public static void MapAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/admin")
            .RequireAuthorization(HemouAuthorizationPolicies.RequireAdmin);

        group.MapGet("/sources", async (AdminConfigurationStore store, CancellationToken ct) =>
            Results.Ok(await store.ListSourcesAsync(ct)));

        group.MapPut("/sources/{name}", async (
            string name,
            AdminSourceDto request,
            AdminConfigurationStore store,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 64 || request.AllowedPrincipals is null || request.AllowedPrincipals.Count == 0)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["source"] = ["Name and at least one allowed principal are required."] });

            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return Results.Ok(await store.UpsertSourceAsync(name.Trim(), request, actor, ct));
        });

        group.MapGet("/jobs", async (
            string? status,
            string? source,
            int? limit,
            int? offset,
            AdminConfigurationStore store,
            CancellationToken ct) =>
            Results.Ok(await store.ListJobsAsync(status, source, limit ?? 50, offset ?? 0, ct)));

        group.MapPost("/jobs/{id:guid}/retry", async (
            Guid id,
            AdminConfigurationStore store,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            var (job, statusCode, error) = await store.RetryJobAsync(id, actor, ct);
            return statusCode switch
            {
                200 => Results.Ok(job),
                404 => Results.Problem(detail: error, statusCode: StatusCodes.Status404NotFound),
                _ => Results.Problem(detail: error, statusCode: StatusCodes.Status409Conflict)
            };
        });

        group.MapGet("/formats", async (AdminConfigurationStore store, CancellationToken ct) =>
            Results.Ok(await store.ListFormatsAsync(ct)));

        group.MapPut("/formats/{name}", async (
            string name,
            AdminFormatDto request,
            AdminConfigurationStore store,
            IEnumerable<IDocumentParser> parsers,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(name) ||
                request.Extensions is null || request.Extensions.Count == 0 ||
                request.Extensions.Any(e => !e.StartsWith('.')) ||
                request.MimeTypes is null || request.MimeTypes.Count == 0 ||
                (request.MaxBytes is <= 0))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["format"] = ["Valid extensions (dot-prefixed), mimeTypes, and positive maxBytes are required."] });
            }

            if (request.Enabled && !string.IsNullOrWhiteSpace(request.ParserName))
            {
                var knownParser = parsers.Any(p => string.Equals(p.Name, request.ParserName, StringComparison.OrdinalIgnoreCase)) ||
                                  string.Equals(request.ParserName, "ParseWorker", StringComparison.OrdinalIgnoreCase) ||
                                  request.ParserName is "Docx" or "Xlsx" or "Pptx" or "DelimitedText" or "StructuredData" or "Html" or "Email" or "ZipArchive";
                if (!knownParser)
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["parserName"] = [$"Unknown parser '{request.ParserName}'."] });
            }

            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return Results.Ok(await store.UpsertFormatAsync(name.Trim(), request, actor, ct));
        });

        group.MapGet("/document-types", async (AdminConfigurationStore store, CancellationToken ct) =>
            Results.Ok(await store.ListDocumentTypesAsync(ct)));

        group.MapPut("/document-types/{name}", async (
            string name,
            AdminDocumentTypeDto request,
            AdminConfigurationStore store,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 64)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["Document type name is required (<= 64 chars)."] });

            var seenFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var field in request.Fields ?? [])
            {
                if (Document.ForbiddenMetadataKeys.Contains(field.Name) || !seenFields.Add(field.Name))
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["fields"] = [$"Invalid or duplicate field name '{field.Name}'."] });

                if (!string.IsNullOrWhiteSpace(field.ValidationRegex))
                {
                    try { _ = new Regex(field.ValidationRegex, RegexOptions.None, TimeSpan.FromMilliseconds(100)); }
                    catch (ArgumentException) { return Results.ValidationProblem(new Dictionary<string, string[]> { ["validationRegex"] = [$"Invalid regex on field '{field.Name}'."] }); }
                }
            }

            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return Results.Ok(await store.UpsertDocumentTypeAsync(name.Trim(), request, actor, ct));
        });

        group.MapGet("/templates", async (AdminConfigurationStore store, CancellationToken ct) =>
            Results.Ok(await store.ListTemplatesAsync(ct)));

        group.MapPut("/templates/{id}", async (
            string id,
            AdminTemplateDto request,
            AdminConfigurationStore store,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(id) || request.SignatureRules is null || request.SignatureRules.Count == 0)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["template"] = ["Template id and signatureRules are required."] });

            foreach (var z in request.Zones ?? [])
            {
                if (z.NormalizedLeft < 0 || z.NormalizedRight > 1 || z.NormalizedLeft >= z.NormalizedRight ||
                    z.NormalizedBottom < 0 || z.NormalizedTop > 1 || z.NormalizedBottom >= z.NormalizedTop)
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["zones"] = [$"Invalid normalized coordinates for zone '{z.FieldName}'."] });
                }
            }

            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return Results.Ok(await store.UpsertTemplateAsync(id.Trim(), request, actor, ct));
        });

        group.MapGet("/index-profiles", async (AdminConfigurationStore store, CancellationToken ct) =>
            Results.Ok(await store.ListIndexProfilesAsync(ct)));

        group.MapPut("/index-profiles/{name}", async (
            string name,
            AdminIndexProfileDto request,
            AdminConfigurationStore store,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(name) ||
                request.EmbeddingDimensions is < 64 or > 4096 ||
                request.TargetTokens <= 0 ||
                request.MaxTokens < request.TargetTokens ||
                request.OverlapTokens < 0 ||
                request.OverlapTokens >= request.TargetTokens)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["indexProfile"] = ["Invalid index profile token/dimension parameters."] });
            }

            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return Results.Ok(await store.UpsertIndexProfileAsync(name.Trim(), request, actor, ct));
        });

        group.MapGet("/ai-providers", async (AdminConfigurationStore store, CancellationToken ct) =>
            Results.Ok(await store.ListAiProvidersAsync(ct)));

        group.MapPut("/ai-providers/{id}", async (
            string id,
            AdminAiProviderUpsertRequest request,
            AdminConfigurationStore store,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(id) ||
                !AllowedProviders.Contains(request.Provider) ||
                !Uri.TryCreate(request.Endpoint, UriKind.Absolute, out _))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["aiProvider"] = ["Invalid provider or endpoint URI."] });
            }

            if (!string.IsNullOrWhiteSpace(request.SecretRef) &&
                (request.SecretRef.StartsWith("sk-", StringComparison.OrdinalIgnoreCase) ||
                 request.SecretRef.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
                 request.SecretRef.Length > 128))
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["secretRef"] = ["secretRef must be a secret key name, never a raw API key."] });
            }

            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return Results.Ok(await store.UpsertAiProviderAsync(id.Trim(), request, actor, ct));
        });

        group.MapGet("/settings", async (AdminConfigurationStore store, CancellationToken ct) =>
            Results.Ok(await store.GetSettingsAsync(ct)));

        group.MapPut("/settings", async (
            AdminSettingsDto request,
            AdminConfigurationStore store,
            ICurrentUserAccessor currentUser,
            CancellationToken ct) =>
        {
            if (request.MaxUploadBytes <= 0 || request.WorkerTimeoutSeconds <= 0 || request.WorkerMemoryMb < 64 || request.RetrievalCacheTtlSeconds <= 0)
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["settings"] = ["Settings numeric bounds are invalid."] });

            var actor = currentUser.GetCurrentUser()?.Subject ?? "system";
            return Results.Ok(await store.UpdateSettingsAsync(request, actor, ct));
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
    }
}

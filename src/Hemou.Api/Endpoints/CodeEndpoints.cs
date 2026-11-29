using Hemou.Application.Identity.Contracts;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.Infrastructure.Identity;
using Mediator;

namespace Hemou.Api.Endpoints;

public static class CodeEndpoints
{
    public static void MapCodeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/code")
            .RequireAuthorization(HemouAuthorizationPolicies.RequireReader);

        group.MapGet("/repositories", async (
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var principals = GetCallerPrincipals(currentUserAccessor);
            var result = await mediator.Send(new ListRepositoriesQuery(principals), ct);
            if (result.IsFailure)
                return Results.Ok(Array.Empty<CodeRepositoryApiResponse>());

            var response = result.Value
                .Select(r => new CodeRepositoryApiResponse(
                    r.Id,
                    r.Name,
                    r.RemoteUrl,
                    r.Branch,
                    r.LastSyncedCommitSha,
                    r.UpdatedAtUtc))
                .ToArray();

            return Results.Ok(response);
        });

        group.MapPost("/repositories/{name}/sync", async (
            string name,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var user = currentUserAccessor.GetRequiredUser();
            var result = await mediator.Send(new SyncRepositoryCommand(name, user.Subject), ct);
            if (result.IsFailure)
            {
                return result.Error.Code switch
                {
                    "software_knowledge.repository_not_found" => Results.NotFound(),
                    "software_knowledge.invalid_repository_name" => Results.BadRequest(new { error = result.Error.Message }),
                    _ => Results.Problem(detail: result.Error.Message, statusCode: StatusCodes.Status400BadRequest)
                };
            }

            var outcome = result.Value;
            var mode = outcome.ChangeKind switch
            {
                RepositorySyncChange.None => "Unchanged",
                RepositorySyncChange.AclOnly => "AclOnly",
                RepositorySyncChange.CommitSynced => outcome.IsInitialSync ? "Initial" : "Incremental",
                _ => "Incremental"
            };

            return Results.Ok(new SyncCodeRepositoryApiResponse(
                outcome.RepositoryName,
                outcome.CommitSha,
                mode,
                outcome.IndexedFiles,
                outcome.RemovedFiles));
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireAdmin);

        group.MapGet("/symbols", async (
            string? q,
            string? repo,
            string? language,
            string? kind,
            int? limit,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var principals = GetCallerPrincipals(currentUserAccessor);
            var effectiveLimit = limit is null or <= 0 ? 20 : Math.Min(limit.Value, 100);

            var result = await mediator.Send(
                new SearchCodeSymbolsQuery(
                    q ?? string.Empty,
                    principals,
                    repo,
                    language,
                    kind,
                    effectiveLimit),
                ct);

            return result.IsFailure
                ? Results.Ok(Array.Empty<CodeSymbolDto>())
                : Results.Ok(result.Value);
        });

        group.MapGet("/snapshots/{repo}/{commit}/{*path}", async (
            string repo,
            string commit,
            string path,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            if (IsUnsafeSnapshotPath(path))
                return Results.BadRequest(new { error = "Invalid snapshot path." });

            var principals = GetCallerPrincipals(currentUserAccessor);
            var result = await mediator.Send(
                new GetCodeSnapshotSourceQuery(repo, commit, path, principals),
                ct);

            if (result.IsFailure)
                return Results.NotFound();

            return Results.Ok(result.Value);
        });
    }

    private static bool IsUnsafeSnapshotPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return true;

        var trimmed = path.Trim();
        if (trimmed.StartsWith('/') || trimmed.StartsWith('\\') || trimmed.Contains('\\') || trimmed.Contains('\0'))
            return true;

        return trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(seg => seg == ".." || seg == ".");
    }

    private static string[] GetCallerPrincipals(ICurrentUserAccessor currentUserAccessor) =>
        currentUserAccessor.GetRequiredUser().AllPrincipals.Select(p => p.ToString()).ToArray();

    private sealed record CodeRepositoryApiResponse(
        Guid Id,
        string Name,
        string RemoteUrl,
        string Branch,
        string? LastSyncedCommitSha,
        DateTimeOffset UpdatedAtUtc);

    private sealed record SyncCodeRepositoryApiResponse(
        string RepositoryName,
        string CommitSha,
        string Mode,
        int FilesProcessed,
        int FilesRemoved);
}

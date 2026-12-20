using Hemou.Application.Identity.Contracts;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Infrastructure.Identity;
using Mediator;

namespace Hemou.Api.Endpoints;

public static class ApiContractEndpoints
{
    public static void MapApiContractEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/contracts")
            .RequireAuthorization(HemouAuthorizationPolicies.RequireReader);

        group.MapGet("", async (
            int? page,
            int? pageSize,
            string? kind,
            Guid? repositoryId,
            string? path,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var principals = GetCallerPrincipals(currentUserAccessor);
            var result = await mediator.Send(
                new ListApiContractsQuery(page ?? 1, pageSize ?? 20, kind, repositoryId, path, principals),
                ct);

            if (result.IsFailure)
                return Results.Problem(detail: result.Error.Message, statusCode: StatusCodes.Status400BadRequest);

            var value = result.Value;
            var items = value.Items
                .Select(c => new ApiContractSummaryApiResponse(
                    c.Id,
                    c.RepositoryId,
                    c.SourceName,
                    c.RelativePath,
                    c.ContractKind,
                    c.SpecVersion,
                    c.Title,
                    c.Version,
                    c.CommitSha,
                    c.OperationCount,
                    c.UpdatedAtUtc))
                .ToArray();

            return Results.Ok(new ApiContractListApiResponse(items, value.TotalCount, value.Page, value.PageSize));
        });

        group.MapGet("/{id:guid}", async (
            Guid id,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var principals = GetCallerPrincipals(currentUserAccessor);
            var result = await mediator.Send(new GetApiContractQuery(id, principals), ct);
            if (result.IsFailure)
                return Results.NotFound();

            var c = result.Value;
            var operations = c.Operations
                .Select(o => new ApiOperationApiResponse(
                    o.Id,
                    o.Identifier,
                    o.OperationKind,
                    o.MethodOrDirection,
                    o.PathOrTopic,
                    o.Summary,
                    o.RequestSchema,
                    o.ResponseSchema,
                    o.EffectiveAuth))
                .ToArray();

            return Results.Ok(new ApiContractDetailApiResponse(
                c.Id,
                c.RepositoryId,
                c.SourceName,
                c.RelativePath,
                c.ContractKind,
                c.SpecVersion,
                c.Title,
                c.Version,
                c.CommitSha,
                c.FileHash,
                c.DependencyFingerprint,
                c.UpdatedAtUtc,
                c.SecuritySchemes,
                operations));
        });
    }

    private static string[] GetCallerPrincipals(ICurrentUserAccessor currentUserAccessor) =>
        currentUserAccessor.GetRequiredUser().AllPrincipals.Select(p => p.ToString()).ToArray();
}
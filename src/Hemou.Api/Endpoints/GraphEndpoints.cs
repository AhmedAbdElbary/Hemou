using Hemou.Application.Identity.Contracts;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Infrastructure.Identity;

namespace Hemou.Api.Endpoints;

public static class GraphEndpoints
{
    private const int DefaultSearchLimit = 20;
    private const int DefaultDepth = 2;

    public static void MapGraphEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/graph")
            .RequireAuthorization(HemouAuthorizationPolicies.RequireReader);

        group.MapGet("/limits", (IServiceGraphReadService graph) => Results.Ok(graph.GetLimits()));

        group.MapGet("/nodes", async (
            string? q,
            int? limit,
            IServiceGraphReadService graph,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(q))
                return Results.Problem(detail: "Query parameter 'q' is required.", statusCode: StatusCodes.Status400BadRequest);

            if (limit is <= 0)
                return Results.Problem(detail: "Query parameter 'limit' must be positive.", statusCode: StatusCodes.Status400BadRequest);

            var nodes = await graph.SearchNodesAsync(q, GetCallerPrincipals(currentUserAccessor), limit ?? DefaultSearchLimit, ct);
            return Results.Ok(nodes);
        });

        group.MapGet("/nodes/{id:guid}/impact", async (
            Guid id,
            string? direction,
            int? depth,
            IServiceGraphReadService graph,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            if (!TryParseDirection(direction, out var parsedDirection))
            {
                return Results.Problem(
                    detail: "Query parameter 'direction' must be 'upstream', 'downstream' or 'both'.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            if (depth is <= 0)
                return Results.Problem(detail: "Query parameter 'depth' must be positive.", statusCode: StatusCodes.Status400BadRequest);

            // Depths above the server maximum are clamped by the read service, not rejected.
            var requestedDepth = depth ?? Math.Min(DefaultDepth, graph.GetLimits().MaxDepth);
            var result = await graph.GetImpactAsync(
                new GraphImpactQuery(id, parsedDirection, requestedDepth),
                GetCallerPrincipals(currentUserAccessor),
                ct);

            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        group.MapGet("/edges/{id:guid}/evidence", async (
            Guid id,
            IServiceGraphReadService graph,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var evidence = await graph.GetEdgeEvidenceAsync(id, GetCallerPrincipals(currentUserAccessor), ct);
            return evidence is null ? Results.NotFound() : Results.Ok(evidence);
        });
    }

    private static bool TryParseDirection(string? value, out GraphTraversalDirection direction)
    {
        direction = GraphTraversalDirection.Upstream;
        if (string.IsNullOrWhiteSpace(value))
            return true;

        switch (value.Trim().ToLowerInvariant())
        {
            case "upstream":
                return true;
            case "downstream":
                direction = GraphTraversalDirection.Downstream;
                return true;
            case "both":
                direction = GraphTraversalDirection.Both;
                return true;
            default:
                return false;
        }
    }

    private static string[] GetCallerPrincipals(ICurrentUserAccessor currentUserAccessor) =>
        currentUserAccessor.GetRequiredUser().AllPrincipals.Select(p => p.ToString()).ToArray();
}

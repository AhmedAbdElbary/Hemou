using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Workflow;
using Hemou.Application.Workflow.Contracts;
using Hemou.Application.Workflow.Queries;
using Hemou.Domain.Identity;
using Hemou.Domain.Workflow;
using Hemou.Infrastructure.Identity;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Api.Endpoints;

public static class ApprovalEndpoints
{
    private static readonly JsonSerializerOptions SseJsonOptions = new(JsonSerializerDefaults.Web);

    public static void MapApprovalEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/approvals", async (
            IMediator mediator,
            CancellationToken ct) =>
        {
            var items = await mediator.Send(new ListApprovalsQuery(), ct);
            return Results.Ok(items);
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireReader);

        app.MapGet("/api/approvals/{id:guid}", async (
            Guid id,
            IMediator mediator,
            CancellationToken ct) =>
        {
            var detail = await mediator.Send(new GetApprovalDetailQuery(id), ct);
            return detail is null ? Results.NotFound() : Results.Ok(detail);
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireReader);

        app.MapPost("/api/approvals/{id:guid}/decision", async (
            Guid id,
            DecideApprovalHttpRequest? request,
            IMediator mediator,
            CancellationToken ct) =>
        {
            if (request is null || request.Action is null || !Enum.IsDefined(request.Action.Value))
            {
                return Results.Problem(
                    title: "Bad Request",
                    detail: "A valid approval decision action is required.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var result = await mediator.Send(
                new DecideApprovalCommand(
                    id,
                    request.Action.Value,
                    request.ExpectedRowVersion,
                    request.ExpectedPayloadHash,
                    request.EditedArgsJson,
                    request.DecisionNote),
                ct);

            if (result.IsSuccess)
                return Results.Ok(result.Value);

            if (result.Error.Code == "workflow.stale_confirmation")
            {
                var refreshed = await mediator.Send(new GetApprovalDetailQuery(id), ct);
                return Results.Problem(
                    title: "Conflict",
                    detail: result.Error.Message,
                    statusCode: StatusCodes.Status409Conflict,
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = result.Error.Code,
                        ["approval"] = refreshed
                    });
            }

            return MapWorkflowError(result.Error);
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireApprover);

        app.MapPost("/api/approvals/{id:guid}/reauthorize", async (
            Guid id,
            ReauthorizeApprovalHttpRequest? request,
            IMediator mediator,
            CancellationToken ct) =>
        {
            if (request is null)
            {
                return Results.Problem(
                    title: "Bad Request",
                    detail: "ExpectedRowVersion and ExpectedPayloadHash are required.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            var result = await mediator.Send(
                new ReauthorizeApprovalCommand(id, request.ExpectedRowVersion, request.ExpectedPayloadHash),
                ct);

            if (result.IsSuccess)
                return Results.Ok(result.Value);

            if (result.Error.Code == "workflow.stale_confirmation")
            {
                var refreshed = await mediator.Send(new GetApprovalDetailQuery(id), ct);
                return Results.Problem(
                    title: "Conflict",
                    detail: result.Error.Message,
                    statusCode: StatusCodes.Status409Conflict,
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = result.Error.Code,
                        ["approval"] = refreshed
                    });
            }

            return MapWorkflowError(result.Error);
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireApprover);

        app.MapGet("/api/workflows/{id:guid}", async (
            Guid id,
            IMediator mediator,
            CancellationToken ct) =>
        {
            var run = await mediator.Send(new GetWorkflowRunQuery(id), ct);
            return run is null ? Results.NotFound() : Results.Ok(run);
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireReader);

        app.MapGet("/api/approvals/stream", async (
            HttpContext httpContext,
            IApprovalEventBroadcaster broadcaster,
            IToolRegistry toolRegistry,
            IDocumentAclChecker documentAclChecker,
            ITokenLifetimeInspector tokenLifetimeInspector,
            ICurrentUserAccessor currentUserAccessor,
            IUserTokenAccessor userTokenAccessor,
            CancellationToken ct) =>
        {
            if (httpContext.Request.Query.ContainsKey("access_token"))
            {
                return Results.Problem(
                    title: "Unauthorized",
                    detail: "Query-string access tokens are not permitted for SSE streams. Use Authorization: Bearer header.",
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            var user = currentUserAccessor.GetCurrentUser();
            var token = userTokenAccessor.GetAccessToken();
            if (user is null || string.IsNullOrWhiteSpace(token))
                return Results.Unauthorized();

            var remaining = tokenLifetimeInspector.GetRemainingLifetime(token);
            if (!remaining.HasValue || remaining.Value <= TimeSpan.Zero)
                return Results.Unauthorized();

            using var expCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            expCts.CancelAfter(remaining.Value);
            var streamCt = expCts.Token;

            var lastEventId = httpContext.Request.Headers.TryGetValue("Last-Event-ID", out var lei)
                ? lei.ToString()
                : null;

            httpContext.Response.StatusCode = StatusCodes.Status200OK;
            httpContext.Response.ContentType = "text/event-stream; charset=utf-8";
            httpContext.Response.Headers.CacheControl = "no-cache";
            await httpContext.Response.WriteAsync(": connected\n\n", streamCt);
            await httpContext.Response.Body.FlushAsync(streamCt);

            try
            {
                await foreach (var item in StreamAuthorizedApprovalEventsAsync(
                    user,
                    token,
                    lastEventId,
                    broadcaster,
                    toolRegistry,
                    documentAclChecker,
                    tokenLifetimeInspector,
                    streamCt))
                {
                    var currentRemaining = tokenLifetimeInspector.GetRemainingLifetime(token);
                    if (!currentRemaining.HasValue || currentRemaining.Value <= TimeSpan.Zero)
                        break;

                    var json = JsonSerializer.Serialize(item.Data, SseJsonOptions);
                    await httpContext.Response.WriteAsync(
                        $"id: {item.EventId}\nevent: {item.EventType}\ndata: {json}\n\n",
                        streamCt);
                    await httpContext.Response.Body.FlushAsync(streamCt);
                }
            }
            catch (OperationCanceledException) when (streamCt.IsCancellationRequested)
            {
            }

            return Results.Empty;
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireReader);
    }

    private static async IAsyncEnumerable<SseItem<ApprovalStatusChangedEvent>> StreamAuthorizedApprovalEventsAsync(
        AuthenticatedUser user,
        string bearerToken,
        string? lastEventId,
        IApprovalEventBroadcaster broadcaster,
        IToolRegistry toolRegistry,
        IDocumentAclChecker documentAclChecker,
        ITokenLifetimeInspector tokenLifetimeInspector,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var callerSubjectPrincipal = $"user:{user.Subject}";
        var isApprover = user.Roles.Any(r => r is HemouRole.Approver or HemouRole.Admin);
        var callerPrincipals = user.AllPrincipals.Select(p => p.ToString()).ToArray();
        var callerScopes = ExtractTokenScopes(bearerToken);

        await foreach (var evt in broadcaster.SubscribeAsync(lastEventId, ct))
        {
            var rem = tokenLifetimeInspector.GetRemainingLifetime(bearerToken);
            if (!rem.HasValue || rem.Value <= TimeSpan.Zero)
                yield break;

            if (evt.ApprovalId == Guid.Empty &&
                string.Equals(evt.Status, "ResyncRequired", StringComparison.Ordinal))
            {
                yield return new SseItem<ApprovalStatusChangedEvent>(evt, eventType: "approval_status_changed")
                {
                    EventId = evt.EventId
                };
                continue;
            }

            var isRequester = string.Equals(evt.RequesterPrincipal, callerSubjectPrincipal, StringComparison.Ordinal);
            if (!isRequester)
            {
                if (!isApprover)
                    continue;

                var def = toolRegistry.Get(evt.ToolName);
                if (def is null || !def.RequiredScopes.All(s => callerScopes.Contains(s)))
                    continue;

                var hasDocAccess = await documentAclChecker.HasAccessToAllAsync(
                    evt.InvolvedDocumentIds,
                    callerPrincipals,
                    ct);
                if (!hasDocAccess)
                    continue;
            }

            yield return new SseItem<ApprovalStatusChangedEvent>(evt, eventType: "approval_status_changed")
            {
                EventId = evt.EventId
            };
        }
    }

    private static HashSet<string> ExtractTokenScopes(string bearerToken)
    {
        var scopes = new HashSet<string>(StringComparer.Ordinal);
        var parts = bearerToken.Split('.');
        if (parts.Length < 2)
            return scopes;

        try
        {
            var padded = parts[1].Replace('-', '+').Replace('_', '/');
            switch (padded.Length % 4)
            {
                case 2: padded += "=="; break;
                case 3: padded += "="; break;
            }

            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(padded)));
            foreach (var claimName in new[] { "scope", "scp" })
            {
                if (!doc.RootElement.TryGetProperty(claimName, out var el))
                    continue;

                if (el.ValueKind == JsonValueKind.String)
                {
                    foreach (var s in (el.GetString() ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        scopes.Add(s);
                }
                else if (el.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in el.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                            scopes.Add(item.GetString()!.Trim());
                    }
                }
            }
        }
        catch (FormatException)
        {
        }
        catch (JsonException)
        {
        }

        return scopes;
    }

    private static IResult MapWorkflowError(DomainError error) =>
        error.Code switch
        {
            "workflow.unauthorized" or "workflow.missing_user_token" or "workflow.reauthorization_required" or "workflow.upstream_unauthorized" =>
                Results.Problem(title: "Unauthorized", detail: error.Message, statusCode: StatusCodes.Status401Unauthorized),
            "workflow.forbidden" or "workflow.separation_of_duties_violation" or "workflow.upstream_forbidden" =>
                Results.Problem(title: "Forbidden", detail: error.Message, statusCode: StatusCodes.Status403Forbidden),
            "workflow.approval_not_found" or "workflow.upstream_not_found" =>
                Results.Problem(title: "Not Found", detail: error.Message, statusCode: StatusCodes.Status404NotFound),
            "workflow.dispatch_in_progress" or "workflow.concurrent_claim_conflict" or "workflow.approval_expired" or "workflow.invalid_state" =>
                Results.Problem(
                    title: "Conflict",
                    detail: error.Message,
                    statusCode: StatusCodes.Status409Conflict,
                    extensions: new Dictionary<string, object?> { ["code"] = error.Code }),
            "workflow.dispatch_capacity_exhausted" or "workflow.dispatch_lease_lost" =>
                Results.Problem(
                    title: "Service Unavailable",
                    detail: error.Message,
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    extensions: new Dictionary<string, object?> { ["code"] = error.Code }),
            _ =>
                Results.Problem(title: "Bad Request", detail: error.Message, statusCode: StatusCodes.Status400BadRequest)
        };
}

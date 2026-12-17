using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text;
using Hemou.Api.Configuration;
using Hemou.Api.Middleware;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Application.Conversation;
using Hemou.Application.Identity.Contracts;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Identity;
using Mediator;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Hemou.Api.Endpoints;

public static class ConversationEndpoints
{
    public static void MapConversationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/chat/stream", async (
            ChatRequest request,
            IMediator mediator,
            IOptions<AiProviderOptions> aiOptions,
            IOptions<ChatSettings> chatSettings,
            ICurrentUserAccessor currentUserAccessor,
            ILogger<Program> logger,
            IPiiRedactor? piiRedactor,
            CancellationToken ct) =>
        {
            var chat = chatSettings.Value;
            var ai = aiOptions.Value;
            var principals = GetCallerPrincipals(currentUserAccessor);

            StreamChatReplyResult result;
            try
            {
                result = await mediator.Send(
                    new StreamChatReplyCommand(
                        request.ConversationId,
                        request.Message,
                        chat.SystemPrompt,
                        chat.MaxMessageLength,
                        ai.ChatModel,
                        ai.Temperature,
                        principals,
                        request.DocumentType,
                        request.Source,
                        request.IncludeSuperseded,
                        request.Mode,
                        request.Scopes),
                    ct);
            }
            catch (CommandValidationException ex)
            {
                return Results.ValidationProblem(ex.Errors);
            }

            if (result.IsCancelled)
                return Results.Empty;

            if (result.IsNotFound)
                return Results.NotFound();

            if (result.IsAbstained)
                return TypedResults.ServerSentEvents(StreamAbstentionAsync(
                    piiRedactor is null ? result.AbstentionMessage! : piiRedactor.RedactText(result.AbstentionMessage!),
                    result.ModelId,
                    result.PersistedConversationId));

            if (result.ProviderException is not null)
                return AiProviderUnavailable(result.ProviderException);

            return TypedResults.ServerSentEvents(
                StreamTokensAsync(
                    result.Updates!,
                    result.FirstToken is null || piiRedactor is null ? result.FirstToken : piiRedactor.RedactText(result.FirstToken),
                    result.ModelId,
                    result.PersistedConversationId,
                    result.ToolCalls,
                    result.ApprovalRequests,
                    result.Citations,
                    result.PersistTurnAsync,
                    logger,
                    piiRedactor,
                    ct));
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireReader)
        .RequireRateLimiting(SecurityRateLimitingServiceRegistration.ChatPolicyName);

        var convGroup = app.MapGroup("/api/chat/conversations")
            .RequireAuthorization(HemouAuthorizationPolicies.RequireReader);

        convGroup.MapGet(string.Empty, async (
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var list = await mediator.Send(new ListConversationsQuery(GetCallerPrincipals(currentUserAccessor)), ct);
            return Results.Ok(list);
        });

        convGroup.MapGet("/{id:guid}", async (
            Guid id,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var detail = await mediator.Send(new GetConversationQuery(id, GetCallerPrincipals(currentUserAccessor)), ct);
            return detail is null ? Results.NotFound() : Results.Ok(detail);
        });

        convGroup.MapPatch("/{id:guid}", async (
            Guid id,
            RenameConversationRequest request,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            try
            {
                var result = await mediator.Send(
                    new RenameConversationCommand(id, request.Title, GetCallerPrincipals(currentUserAccessor)),
                    ct);

                return result.IsFailure ? Results.NotFound() : Results.NoContent();
            }
            catch (CommandValidationException ex)
            {
                return Results.ValidationProblem(ex.Errors);
            }
        });

        convGroup.MapDelete("/{id:guid}", async (
            Guid id,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var result = await mediator.Send(
                new DeleteConversationCommand(id, GetCallerPrincipals(currentUserAccessor)),
                ct);

            return result.IsFailure ? Results.NotFound() : Results.NoContent();
        });

        app.MapPost("/api/chat/messages/{id:guid}/feedback", async (
            Guid id,
            SubmitFeedbackRequest request,
            IMediator mediator,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var principals = GetCallerPrincipals(currentUserAccessor);
            if (principals.Length == 0)
                return Results.Unauthorized();

            try
            {
                var result = await mediator.Send(
                    new SubmitFeedbackCommand(id, principals[0], request.Rating, request.ReasonTag, request.Comment),
                    ct);

                if (result.IsFailure)
                {
                    return result.Error.Code == "Conversation.MessageNotFound"
                        ? Results.NotFound(new { error = result.Error.Message })
                        : Results.BadRequest(new { error = result.Error.Message });
                }

                return Results.Ok(result.Value);
            }
            catch (CommandValidationException ex)
            {
                return Results.ValidationProblem(ex.Errors);
            }
        }).RequireAuthorization(HemouAuthorizationPolicies.RequireReader);
    }

    private static string[] GetCallerPrincipals(ICurrentUserAccessor currentUserAccessor) =>
        currentUserAccessor.GetRequiredUser().AllPrincipals.Select(p => p.ToString()).ToArray();

    private static async IAsyncEnumerable<SseItem<ChatStreamEvent>> StreamAbstentionAsync(
        string message,
        string modelId,
        Guid? conversationId)
    {
        var convIdStr = conversationId?.ToString();
        yield return new SseItem<ChatStreamEvent>(
            new ChatStreamEvent("delta", message, modelId, ConversationId: convIdStr),
            eventType: "delta");
        yield return new SseItem<ChatStreamEvent>(
            new ChatStreamEvent("done", ModelId: modelId, ConversationId: convIdStr),
            eventType: "done");
        await Task.CompletedTask;
    }

    private static async IAsyncEnumerable<SseItem<ChatStreamEvent>> StreamTokensAsync(
        IAsyncEnumerator<ChatResponseUpdate> updates,
        string? firstToken,
        string modelId,
        Guid? conversationId,
        IReadOnlyList<ToolCallEventDto> toolCalls,
        IReadOnlyList<ApprovalRequiredEventDto> approvalRequests,
        IReadOnlyList<CitationEventDto> citations,
        Func<string, CancellationToken, Task>? persistTurnAsync,
        ILogger logger,
        IPiiRedactor? piiRedactor,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var convIdStr = conversationId?.ToString();
        var fullText = new StringBuilder();

        try
        {
            foreach (var toolCall in toolCalls)
            {
                yield return new SseItem<ChatStreamEvent>(
                    new ChatStreamEvent("tool_call", ModelId: modelId, ConversationId: convIdStr, ToolCall: toolCall),
                    eventType: "tool_call");
            }

            foreach (var approval in approvalRequests)
            {
                yield return new SseItem<ChatStreamEvent>(
                    new ChatStreamEvent("approval_required", ModelId: modelId, ConversationId: convIdStr, ApprovalRequired: approval),
                    eventType: "approval_required");
            }
            if (firstToken is not null)
            {
                fullText.Append(firstToken);
                yield return new SseItem<ChatStreamEvent>(
                    new ChatStreamEvent("delta", firstToken, modelId, ConversationId: convIdStr),
                    eventType: "delta");
            }

            var failed = false;
            while (true)
            {
                string? text;
                try
                {
                    if (!await updates.MoveNextAsync())
                        break;

                    text = updates.Current.Text;
                }
                catch (Exception) when (ct.IsCancellationRequested)
                {
                    yield break;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "AI provider failed after streaming started.");
                    failed = true;
                    break;
                }

                if (!string.IsNullOrEmpty(text))
                {
                    var safeText = piiRedactor is null ? text : piiRedactor.RedactText(text);
                    fullText.Append(safeText);
                    yield return new SseItem<ChatStreamEvent>(
                        new ChatStreamEvent("delta", safeText, modelId, ConversationId: convIdStr),
                        eventType: "delta");
                }
            }

            if (failed)
            {
                yield return new SseItem<ChatStreamEvent>(
                    new ChatStreamEvent("error", "The AI provider stopped responding. Please try again.", modelId),
                    eventType: "error");
                yield break;
            }

            foreach (var citation in citations)
            {
                yield return new SseItem<ChatStreamEvent>(
                    new ChatStreamEvent("citation", ModelId: modelId, Citation: citation, ConversationId: convIdStr),
                    eventType: "citation");
            }

            if (persistTurnAsync is not null)
                await persistTurnAsync(fullText.ToString(), ct);

            yield return new SseItem<ChatStreamEvent>(
                new ChatStreamEvent("done", ModelId: modelId, ConversationId: convIdStr),
                eventType: "done");
        }
        finally
        {
            await updates.DisposeAsync();
        }
    }

    private static IResult AiProviderUnavailable(Exception ex) =>
        Results.Problem(
            detail: ex switch
            {
                HttpRequestException { StatusCode: null } => "AI provider is unreachable.",
                HttpRequestException { StatusCode: { } status } => $"AI provider returned {(int)status}.",
                _ => "AI provider failed to respond."
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);
}

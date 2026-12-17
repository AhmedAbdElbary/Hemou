using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hemou.Infrastructure.Security;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Hemou.Infrastructure.Ai;

internal static class OpenAiWireProtocol
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static async Task<ChatResponse> SendChatAsync(
        HttpClient httpClient,
        Uri requestUri,
        string? apiKey,
        bool isAzure,
        string model,
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        string? authScheme = null,
        string? authHeaderName = null)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);

        using var req = BuildChatRequest(requestUri, apiKey, isAzure, model, messages, options, stream: false, authScheme, authHeaderName);
        using var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        await ThrowIfUpstreamErrorAsync(resp, "Chat provider", apiKey, httpClient.MaxResponseContentBufferSize, cts.Token);
        var body = await BoundedResponseReader.ReadAsStringAsync(resp.Content, httpClient.MaxResponseContentBufferSize, cts.Token);

        var parsed = JsonSerializer.Deserialize<ChatCompletionDto>(body, JsonOptions)
            ?? throw new InvalidOperationException("Chat provider returned empty JSON.");

        var choice = parsed.Choices?.FirstOrDefault();
        var contents = new List<AIContent>();
        if (!string.IsNullOrEmpty(choice?.Message?.Content))
            contents.Add(new TextContent(choice.Message.Content));

        if (choice?.Message?.ToolCalls is { Count: > 0 } toolCalls)
        {
            foreach (var tc in toolCalls)
            {
                IDictionary<string, object?>? args = null;
                if (!string.IsNullOrWhiteSpace(tc.Function?.Arguments))
                    args = JsonSerializer.Deserialize<Dictionary<string, object?>>(tc.Function.Arguments, JsonOptions);

                contents.Add(new FunctionCallContent(
                    tc.Id ?? Guid.NewGuid().ToString("N"),
                    tc.Function?.Name ?? string.Empty,
                    args));
            }
        }

        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, contents))
        {
            ModelId = parsed.Model ?? model,
            FinishReason = MapFinishReason(choice?.FinishReason),
            Usage = parsed.Usage is null
                ? null
                : new UsageDetails
                {
                    InputTokenCount = parsed.Usage.PromptTokens,
                    OutputTokenCount = parsed.Usage.CompletionTokens,
                    TotalTokenCount = parsed.Usage.TotalTokens
                }
        };

        return response;
    }

    public static async IAsyncEnumerable<ChatResponseUpdate> StreamChatAsync(
        HttpClient httpClient,
        Uri requestUri,
        string? apiKey,
        bool isAzure,
        string model,
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        TimeSpan timeout,
        [EnumeratorCancellation] CancellationToken cancellationToken,
        string? authScheme = null,
        string? authHeaderName = null,
        ILogger? logger = null)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);

        using var req = BuildChatRequest(requestUri, apiKey, isAzure, model, messages, options, stream: true, authScheme, authHeaderName);
        using var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        await ThrowIfUpstreamErrorAsync(resp, "Chat provider stream", apiKey, httpClient.MaxResponseContentBufferSize, cts.Token);

        await using var stream = await BoundedResponseReader.OpenReadStreamAsync(resp.Content, httpClient.MaxResponseContentBufferSize, cts.Token);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var pendingToolCalls = new SortedDictionary<int, StreamingToolCallAccumulator>();
        string? lastModelId = null;

        string? line;
        while ((line = await reader.ReadLineAsync(cts.Token)) is not null)
        {
            cts.Token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:", StringComparison.Ordinal))
                continue;

            var payload = line[5..].Trim();
            if (payload == "[DONE]")
            {
                if (pendingToolCalls.Count > 0)
                {
                    var flushed = new List<AIContent>(pendingToolCalls.Count);
                    FlushToolCalls(pendingToolCalls, flushed);
                    yield return new ChatResponseUpdate(ChatRole.Assistant, flushed)
                    {
                        ModelId = lastModelId ?? model
                    };
                }

                yield break;
            }

            var chunk = JsonSerializer.Deserialize<ChatStreamChunkDto>(payload, JsonOptions);
            if (chunk is null)
                continue;

            lastModelId = chunk.Model ?? lastModelId;

            var choice = chunk.Choices?.FirstOrDefault();
            var delta = choice?.Delta;
            var contents = new List<AIContent>();
            if (!string.IsNullOrEmpty(delta?.Content))
                contents.Add(new TextContent(delta.Content));

            if (delta?.ToolCalls is { Count: > 0 } toolCalls)
            {
                foreach (var tc in toolCalls)
                {
                    var index = tc.Index ?? 0;
                    if (!pendingToolCalls.TryGetValue(index, out var accumulator))
                    {
                        accumulator = new StreamingToolCallAccumulator();
                        pendingToolCalls[index] = accumulator;
                    }

                    accumulator.Append(tc);
                }
            }

            if (!string.IsNullOrEmpty(choice?.FinishReason) && pendingToolCalls.Count > 0)
            {
                if (IsToolCallCompletionFinishReason(choice.FinishReason))
                {
                    FlushToolCalls(pendingToolCalls, contents);
                }
                else
                {
                    var discardedCount = pendingToolCalls.Count;
                    pendingToolCalls.Clear();
                    logger?.LogWarning(
                        "Discarding {ToolCallCount} pending streaming tool call(s) due to finish_reason '{FinishReason}'.",
                        discardedCount,
                        choice.FinishReason);
                    throw new InvalidOperationException(
                        $"Upstream streaming tool call did not complete (finish_reason='{choice.FinishReason}').");
                }
            }

            if (chunk.Usage is not null)
            {
                contents.Add(new UsageContent(new UsageDetails
                {
                    InputTokenCount = chunk.Usage.PromptTokens,
                    OutputTokenCount = chunk.Usage.CompletionTokens,
                    TotalTokenCount = chunk.Usage.TotalTokens
                }));
            }

            if (contents.Count > 0)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, contents)
                {
                    ModelId = chunk.Model ?? model,
                    FinishReason = MapFinishReason(choice?.FinishReason)
                };
            }
        }

        if (pendingToolCalls.Count > 0)
        {
            var discardedCount = pendingToolCalls.Count;
            pendingToolCalls.Clear();
            logger?.LogWarning(
                "Discarding {ToolCallCount} pending streaming tool call(s) because the SSE stream reached EOF without [DONE] or a completion finish_reason.",
                discardedCount);
            throw new InvalidOperationException(
                "Upstream streaming response ended prematurely before completing pending tool calls.");
        }
    }

    public static async Task<GeneratedEmbeddings<Embedding<float>>> SendEmbeddingsAsync(
        HttpClient httpClient,
        Uri requestUri,
        string? apiKey,
        bool isAzure,
        string model,
        int expectedDimensions,
        IEnumerable<string> values,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        string? authScheme = null,
        string? authHeaderName = null)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);

        var inputList = values.ToArray();
        var payload = new { model, input = inputList };
        using var req = new HttpRequestMessage(HttpMethod.Post, requestUri)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json")
        };
        ApplyAuth(req, apiKey, isAzure, authScheme, authHeaderName);

        using var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        await ThrowIfUpstreamErrorAsync(resp, "Embedding provider", apiKey, httpClient.MaxResponseContentBufferSize, cts.Token);
        var body = await BoundedResponseReader.ReadAsStringAsync(resp.Content, httpClient.MaxResponseContentBufferSize, cts.Token);

        var parsed = JsonSerializer.Deserialize<EmbeddingResponseDto>(body, JsonOptions)
            ?? throw new InvalidOperationException("Embedding provider returned empty JSON.");

        var embeddings = new GeneratedEmbeddings<Embedding<float>>();
        foreach (var item in (parsed.Data ?? []).OrderBy(d => d.Index))
        {
            if (item.Embedding is null || item.Embedding.Length != expectedDimensions)
            {
                throw new InvalidOperationException(
                    $"Embedding dimension mismatch: expected {expectedDimensions}, got {item.Embedding?.Length ?? 0}.");
            }

            embeddings.Add(new Embedding<float>(item.Embedding) { ModelId = parsed.Model ?? model });
        }

        return embeddings;
    }

    private static async Task ThrowIfUpstreamErrorAsync(
        HttpResponseMessage response,
        string operation,
        string? apiKey,
        long maxResponseBytes,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        var errorBody = await BoundedResponseReader.ReadErrorPrefixAsync(response.Content, maxResponseBytes, cancellationToken);
        throw UpstreamErrorSanitizer.CreateException(operation, response.StatusCode, errorBody, apiKey);
    }

    private static HttpRequestMessage BuildChatRequest(
        Uri requestUri,
        string? apiKey,
        bool isAzure,
        string model,
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        bool stream,
        string? authScheme = null,
        string? authHeaderName = null)
    {
        var wireMessages = messages.Select(m => new
        {
            role = m.Role.Value,
            content = m.Text ?? string.Empty
        }).ToArray();

        object? tools = options?.Tools is { Count: > 0 }
            ? options.Tools.OfType<AIFunction>().Select(f => new
            {
                type = "function",
                function = new
                {
                    name = f.Name,
                    description = f.Description,
                    parameters = f.JsonSchema
                }
            }).ToArray()
            : null;

        var payload = new
        {
            model,
            messages = wireMessages,
            temperature = options?.Temperature,
            max_tokens = options?.MaxOutputTokens,
            stream,
            stream_options = stream ? new { include_usage = true } : null,
            tools
        };

        var req = new HttpRequestMessage(HttpMethod.Post, requestUri)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json")
        };
        ApplyAuth(req, apiKey, isAzure, authScheme, authHeaderName);
        return req;
    }

    private static void ApplyAuth(
        HttpRequestMessage req,
        string? apiKey,
        bool isAzure,
        string? authScheme,
        string? authHeaderName)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            return;

        var scheme = string.IsNullOrWhiteSpace(authScheme)
            ? (isAzure ? "api-key" : "bearer")
            : authScheme;

        switch (scheme)
        {
            case "none":
                return;
            case "api-key":
                req.Headers.Add("api-key", apiKey);
                break;
            case "custom-header" when !string.IsNullOrWhiteSpace(authHeaderName):
                req.Headers.Add(authHeaderName, apiKey);
                break;
            default:
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                break;
        }
    }

    private static ChatFinishReason? MapFinishReason(string? reason) => reason switch
    {
        "stop" => ChatFinishReason.Stop,
        "length" => ChatFinishReason.Length,
        "tool_calls" => ChatFinishReason.ToolCalls,
        "content_filter" => ChatFinishReason.ContentFilter,
        _ => null
    };

    private static bool IsToolCallCompletionFinishReason(string finishReason) =>
        string.Equals(finishReason, "tool_calls", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(finishReason, "stop", StringComparison.OrdinalIgnoreCase);

    private static void FlushToolCalls(
        SortedDictionary<int, StreamingToolCallAccumulator> pendingToolCalls,
        List<AIContent> target)
    {
        try
        {
            foreach (var (_, accumulator) in pendingToolCalls)
            {
                target.Add(new FunctionCallContent(
                    accumulator.Id ?? Guid.NewGuid().ToString("N"),
                    accumulator.Name ?? string.Empty,
                    ParseToolArguments(accumulator.GetArgumentsJson())));
            }
        }
        finally
        {
            pendingToolCalls.Clear();
        }
    }

    private static IDictionary<string, object?> ParseToolArguments(string? rawArguments)
    {
        if (string.IsNullOrWhiteSpace(rawArguments))
            return new Dictionary<string, object?>();

        try
        {
            using var document = JsonDocument.Parse(rawArguments);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("Streaming tool call arguments must be a JSON object.");

            return JsonSerializer.Deserialize<Dictionary<string, object?>>(rawArguments, JsonOptions)
                ?? throw new InvalidOperationException("Streaming tool call arguments must be a JSON object.");
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("Streaming tool call arguments contained malformed or truncated JSON.");
        }
    }
}

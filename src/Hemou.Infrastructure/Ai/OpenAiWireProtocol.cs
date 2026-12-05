using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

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
        CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);

        using var req = BuildChatRequest(requestUri, apiKey, isAzure, model, messages, options, stream: false);
        using var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        var body = await resp.Content.ReadAsStringAsync(cts.Token);
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"Chat provider returned HTTP {(int)resp.StatusCode}: {body}", null, resp.StatusCode);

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
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);

        using var req = BuildChatRequest(requestUri, apiKey, isAzure, model, messages, options, stream: true);
        using var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        if (!resp.IsSuccessStatusCode)
        {
            var errBody = await resp.Content.ReadAsStringAsync(cts.Token);
            throw new HttpRequestException($"Chat provider stream returned HTTP {(int)resp.StatusCode}: {errBody}", null, resp.StatusCode);
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        string? line;
        while ((line = await reader.ReadLineAsync(cts.Token)) is not null)
        {
            cts.Token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line) || !line.StartsWith("data:", StringComparison.Ordinal))
                continue;

            var payload = line[5..].Trim();
            if (payload == "[DONE]")
                yield break;

            var chunk = JsonSerializer.Deserialize<ChatStreamChunkDto>(payload, JsonOptions);
            if (chunk is null)
                continue;

            var delta = chunk.Choices?.FirstOrDefault()?.Delta;
            var contents = new List<AIContent>();
            if (!string.IsNullOrEmpty(delta?.Content))
                contents.Add(new TextContent(delta.Content));

            if (delta?.ToolCalls is { Count: > 0 } toolCalls)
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
                    FinishReason = MapFinishReason(chunk.Choices?.FirstOrDefault()?.FinishReason)
                };
            }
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
        CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);

        var inputList = values.ToArray();
        var payload = new { model, input = inputList };
        using var req = new HttpRequestMessage(HttpMethod.Post, requestUri)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json")
        };
        ApplyAuth(req, apiKey, isAzure);

        using var resp = await httpClient.SendAsync(req, cts.Token);
        var body = await resp.Content.ReadAsStringAsync(cts.Token);
        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException($"Embedding provider returned HTTP {(int)resp.StatusCode}: {body}", null, resp.StatusCode);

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

    private static HttpRequestMessage BuildChatRequest(
        Uri requestUri,
        string? apiKey,
        bool isAzure,
        string model,
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        bool stream)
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
        ApplyAuth(req, apiKey, isAzure);
        return req;
    }

    private static void ApplyAuth(HttpRequestMessage req, string? apiKey, bool isAzure)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            return;

        if (isAzure)
            req.Headers.Add("api-key", apiKey);
        else
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
    }

    private static ChatFinishReason? MapFinishReason(string? reason) => reason switch
    {
        "stop" => ChatFinishReason.Stop,
        "length" => ChatFinishReason.Length,
        "tool_calls" => ChatFinishReason.ToolCalls,
        "content_filter" => ChatFinishReason.ContentFilter,
        _ => null
    };

    private sealed record ChatCompletionDto(string? Model, List<ChatChoiceDto>? Choices, UsageDto? Usage);
    private sealed record ChatChoiceDto(
        ChatMessageDto? Message,
        [property: JsonPropertyName("finish_reason")] string? FinishReason);
    private sealed record ChatMessageDto(
        string? Role,
        string? Content,
        [property: JsonPropertyName("tool_calls")] List<ToolCallDto>? ToolCalls);
    private sealed record ToolCallDto(string? Id, string? Type, FunctionCallDto? Function);
    private sealed record FunctionCallDto(string? Name, string? Arguments);
    private sealed record UsageDto(
        [property: JsonPropertyName("prompt_tokens")] int PromptTokens,
        [property: JsonPropertyName("completion_tokens")] int CompletionTokens,
        [property: JsonPropertyName("total_tokens")] int TotalTokens);
    private sealed record ChatStreamChunkDto(string? Model, List<ChatStreamChoiceDto>? Choices, UsageDto? Usage);
    private sealed record ChatStreamChoiceDto(
        ChatDeltaDto? Delta,
        [property: JsonPropertyName("finish_reason")] string? FinishReason);
    private sealed record ChatDeltaDto(
        string? Content,
        [property: JsonPropertyName("tool_calls")] List<ToolCallDto>? ToolCalls);
    private sealed record EmbeddingResponseDto(string? Model, List<EmbeddingItemDto>? Data);
    private sealed record EmbeddingItemDto(int Index, float[]? Embedding);
}

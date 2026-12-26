using Microsoft.Extensions.AI;

namespace Hemou.Infrastructure.Ai;

public sealed class OpenAiChatAdapter(
    HttpClient httpClient,
    AiProviderOptions options,
    string? authScheme = null,
    string? authHeaderName = null) : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? chatOptions = null,
        CancellationToken cancellationToken = default)
    {
        var uri = new Uri(options.Endpoint.TrimEnd('/') + "/v1/chat/completions");
        return OpenAiWireProtocol.SendChatAsync(
            httpClient,
            uri,
            options.ApiKey,
            isAzure: false,
            options.ChatModel,
            messages,
            chatOptions,
            TimeSpan.FromSeconds(options.RequestTimeoutSeconds),
            cancellationToken,
            authScheme,
            authHeaderName);
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? chatOptions = null,
        CancellationToken cancellationToken = default)
    {
        var uri = new Uri(options.Endpoint.TrimEnd('/') + "/v1/chat/completions");
        return OpenAiWireProtocol.StreamChatAsync(
            httpClient,
            uri,
            options.ApiKey,
            isAzure: false,
            options.ChatModel,
            messages,
            chatOptions,
            TimeSpan.FromSeconds(options.RequestTimeoutSeconds),
            cancellationToken,
            authScheme,
            authHeaderName);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }
}

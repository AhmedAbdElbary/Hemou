using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Hemou.Infrastructure.Ai;

public sealed class AzureOpenAiChatAdapter(
    HttpClient httpClient,
    AiProviderOptions options,
    string? authScheme = null,
    string? authHeaderName = null,
    ILogger? logger = null) : IChatClient
{
    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? chatOptions = null,
        CancellationToken cancellationToken = default)
    {
        return OpenAiWireProtocol.SendChatAsync(
            httpClient,
            BuildUri(),
            options.ApiKey,
            isAzure: true,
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
        return OpenAiWireProtocol.StreamChatAsync(
            httpClient,
            BuildUri(),
            options.ApiKey,
            isAzure: true,
            options.ChatModel,
            messages,
            chatOptions,
            TimeSpan.FromSeconds(options.RequestTimeoutSeconds),
            cancellationToken,
            authScheme,
            authHeaderName,
            logger);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private Uri BuildUri()
    {
        var deployment = string.IsNullOrWhiteSpace(options.DeploymentName)
            ? options.ChatModel
            : options.DeploymentName;
        return new Uri($"{options.Endpoint.TrimEnd('/')}/openai/deployments/{Uri.EscapeDataString(deployment)}/chat/completions?api-version={Uri.EscapeDataString(options.ApiVersion)}");
    }
}

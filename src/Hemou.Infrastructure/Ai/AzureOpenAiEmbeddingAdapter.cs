using Microsoft.Extensions.AI;

namespace Hemou.Infrastructure.Ai;

public sealed class AzureOpenAiEmbeddingAdapter(
    HttpClient httpClient,
    AiProviderOptions options,
    string? authScheme = null,
    string? authHeaderName = null) : IEmbeddingGenerator<string, Embedding<float>>
{
    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? generationOptions = null,
        CancellationToken cancellationToken = default)
    {
        var deployment = string.IsNullOrWhiteSpace(options.DeploymentName)
            ? options.EmbeddingModel
            : options.DeploymentName;
        var uri = new Uri($"{options.Endpoint.TrimEnd('/')}/openai/deployments/{Uri.EscapeDataString(deployment)}/embeddings?api-version={Uri.EscapeDataString(options.ApiVersion)}");

        return OpenAiWireProtocol.SendEmbeddingsAsync(
            httpClient,
            uri,
            options.ApiKey,
            isAzure: true,
            options.EmbeddingModel,
            options.EmbeddingDimensions,
            values,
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

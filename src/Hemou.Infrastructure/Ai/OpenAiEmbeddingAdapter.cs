using Microsoft.Extensions.AI;

namespace Hemou.Infrastructure.Ai;

public sealed class OpenAiEmbeddingAdapter(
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
        var uri = new Uri(options.Endpoint.TrimEnd('/') + "/v1/embeddings");
        return OpenAiWireProtocol.SendEmbeddingsAsync(
            httpClient,
            uri,
            options.ApiKey,
            isAzure: false,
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

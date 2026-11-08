using Microsoft.Extensions.AI;

namespace Hemou.Api.Tests.Fakes;

public sealed class FakeEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    public Func<IEnumerable<string>, EmbeddingGenerationOptions?, CancellationToken, Task<GeneratedEmbeddings<Embedding<float>>>>? GenerateHandler { get; set; }

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default) =>
        GenerateHandler is not null
            ? GenerateHandler(values, options, cancellationToken)
            : Task.FromResult(new GeneratedEmbeddings<Embedding<float>>([new Embedding<float>(new float[1024])]));

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose() { }
}

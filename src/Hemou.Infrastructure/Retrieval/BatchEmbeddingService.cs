using Hemou.Application.Knowledge.Contracts;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Ai;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Retrieval;

public sealed class BatchEmbeddingService(
    IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
    IIndexProfileProvider profileProvider,
    IOptions<EmbeddingBatchOptions> batchOptions,
    IIngestionAiProviderRouter? router = null) : IBatchEmbeddingService
{
    public async Task<EmbeddingBatchResult> EmbedAsync(
        IReadOnlyList<string> texts,
        string profileName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(texts);

        if (texts.Count == 0)
            return new EmbeddingBatchResult([], 0);

        var profile = profileProvider.Get(profileName);
        var ctx = IngestionAiContext.Current;
        var activeGenerator = router is not null && ctx is not null
            ? await router.ResolveEmbeddingGeneratorAsync(profileName, ctx.SourceName, ctx.DocumentId, cancellationToken)
            : embeddingGenerator;

        var batchSize = batchOptions.Value.EmbeddingBatchSize;
        var vectors = new List<float[]>(texts.Count);
        var callCount = 0;

        for (var offset = 0; offset < texts.Count; offset += batchSize)
        {
            var count = Math.Min(batchSize, texts.Count - offset);
            var batch = texts.Skip(offset).Take(count).ToArray();

            var embeddings = await activeGenerator.GenerateAsync(
                batch,
                new EmbeddingGenerationOptions { ModelId = profile.EmbeddingModel },
                cancellationToken: cancellationToken);
            callCount++;

            if (embeddings.Count != batch.Length)
                throw new InvalidOperationException(
                    $"Embedding provider returned {embeddings.Count} vectors for a batch of {batch.Length} texts.");

            foreach (var embedding in embeddings)
            {
                var array = embedding.Vector.ToArray();
                if (array.Length == 0 || array.Length != profile.EmbeddingDimensions)
                    throw new EmbeddingDimensionMismatchException(profile.Name, profile.EmbeddingDimensions, array.Length);

                if (array.All(v => v == 0f))
                    throw new EmbeddingDimensionMismatchException(profile.Name, profile.EmbeddingDimensions, 0);

                vectors.Add(array);
            }
        }

        return new EmbeddingBatchResult(vectors, callCount);
    }
}

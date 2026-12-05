using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Resilience;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Caching;

public sealed class BoundedEmbeddingCache(
    IBatchEmbeddingService inner,
    IIndexProfileProvider profileProvider,
    IOptions<CachingOptions> options,
    HemouResiliencePipelines? resiliencePipelines = null) : IBatchEmbeddingService
{
    private readonly ConcurrentDictionary<string, float[]> _cache = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _fifo = new();

    public async Task<EmbeddingBatchResult> EmbedAsync(
        IReadOnlyList<string> texts,
        string profileName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.Count == 0)
            return new EmbeddingBatchResult([], 0);

        var maxEntries = options.Value.EmbeddingCacheMaxEntries;
        if (maxEntries <= 0)
            return await ExecuteInnerAsync(texts, profileName, cancellationToken);

        var profile = profileProvider.Get(profileName);
        var resultVectors = new float[texts.Count][];
        var missingIndices = new List<int>();
        var missingTexts = new List<string>();
        var missingKeys = new List<string>();

        for (var i = 0; i < texts.Count; i++)
        {
            var key = BuildKey(profile.EmbeddingModel, profile.Name, texts[i]);
            if (_cache.TryGetValue(key, out var cached))
            {
                resultVectors[i] = cached;
            }
            else
            {
                missingIndices.Add(i);
                missingTexts.Add(texts[i]);
                missingKeys.Add(key);
            }
        }

        if (missingTexts.Count == 0)
            return new EmbeddingBatchResult(resultVectors, 0);

        var computed = await ExecuteInnerAsync(missingTexts, profileName, cancellationToken);
        for (var j = 0; j < missingIndices.Count; j++)
        {
            var vec = computed.Vectors[j];
            resultVectors[missingIndices[j]] = vec;
            PutBounded(missingKeys[j], vec, maxEntries);
        }

        return new EmbeddingBatchResult(resultVectors, computed.CallCount);
    }

    private async Task<EmbeddingBatchResult> ExecuteInnerAsync(
        IReadOnlyList<string> texts,
        string profileName,
        CancellationToken cancellationToken)
    {
        if (resiliencePipelines is null)
            return await inner.EmbedAsync(texts, profileName, cancellationToken);

        return await resiliencePipelines.EmbeddingPipeline.ExecuteAsync(
            async ct => await inner.EmbedAsync(texts, profileName, ct),
            cancellationToken);
    }

    private void PutBounded(string key, float[] vector, int maxEntries)
    {
        if (_cache.TryAdd(key, vector))
        {
            _fifo.Enqueue(key);
            while (_cache.Count > maxEntries && _fifo.TryDequeue(out var evictKey))
                _cache.TryRemove(evictKey, out _);
        }
    }

    private static string BuildKey(string model, string profile, string text)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        return $"{model}|{profile}|{hash}";
    }
}

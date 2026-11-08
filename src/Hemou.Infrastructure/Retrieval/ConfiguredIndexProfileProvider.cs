using Hemou.Application.Retrieval.Contracts;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Retrieval;

public sealed class ConfiguredIndexProfileProvider(IOptions<IndexProfileOptions> options) : IIndexProfileProvider
{
    public IndexProfileDescriptor Get(string profileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileName);

        if (!options.Value.TryGetValue(profileName, out var item))
            throw new KeyNotFoundException($"Index profile '{profileName}' is not configured.");

        return new IndexProfileDescriptor(
            profileName,
            item.EmbeddingModel,
            item.EmbeddingDimensions,
            item.FullTextConfig,
            item.Chunking.TargetTokens,
            item.Chunking.MaxTokens,
            item.Chunking.OverlapTokens);
    }
}

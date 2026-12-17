using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Caching;

public sealed class CachingOptions
{
    public const string SectionName = "Hemou:Caching";

    [Range(0, 1_000_000)]
    public int EmbeddingCacheMaxEntries { get; init; } = 10_000;

    public bool RetrievalCacheEnabled { get; init; } = false;

    [Range(1, 3600)]
    public int RetrievalCacheTtlSeconds { get; init; } = 60;
}

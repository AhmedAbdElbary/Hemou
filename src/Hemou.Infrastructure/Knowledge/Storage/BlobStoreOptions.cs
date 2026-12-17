using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Knowledge.Storage;

public sealed class BlobStoreOptions
{
    public const string SectionName = "Hemou:BlobStore";

    [Required]
    public string Provider { get; init; } = string.Empty;

    public string? LocalRootPath { get; init; }

    public S3BlobStoreOptions? S3 { get; init; }

    [Range(1, 10_000)]
    public int GcBatchSize { get; init; } = 100;

    public bool AllowSharedLocalVolumeInSplitRole { get; init; }
}

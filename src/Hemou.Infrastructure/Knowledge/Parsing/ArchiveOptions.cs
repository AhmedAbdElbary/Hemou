using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Knowledge.Parsing;

public sealed class ArchiveOptions
{
    public const string SectionName = "Hemou:Archives";

    [Range(1, 20)]
    public int MaxDepth { get; init; } = 3;

    [Range(1, 100_000)]
    public int MaxEntryCount { get; init; } = 500;

    [Range(1024, 2_147_483_648)]
    public long MaxUncompressedBytes { get; init; } = 104_857_600;

    [Range(1.0, 10_000.0)]
    public double MaxCompressionRatio { get; init; } = 100.0;
}

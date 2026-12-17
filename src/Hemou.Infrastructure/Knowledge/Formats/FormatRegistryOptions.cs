using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Knowledge.Formats;

public sealed class FormatRegistryOptions
{
    public const string SectionName = "Hemou:Formats";

    public string[] DeniedExtensions { get; init; } = [];

    public string[] DeniedMimeTypes { get; init; } = [];

    [Range(1, long.MaxValue)]
    public long DefaultMaxBytes { get; init; }

    [Range(1, 3600)]
    public int ParseTimeoutSeconds { get; init; }

    [Range(1, 100_000)]
    public int MaxPages { get; init; }

    [Range(16, 65_536)]
    public int SniffHeadBytes { get; init; }

    public FormatRuleOptions[] Rules { get; init; } = [];
}

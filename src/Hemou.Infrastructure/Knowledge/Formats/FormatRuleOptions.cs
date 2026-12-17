using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Knowledge.Formats;

public sealed class FormatRuleOptions
{
    [Required]
    public string Name { get; init; } = string.Empty;

    public string[] Extensions { get; init; } = [];

    public string[] MimeTypes { get; init; } = [];

    public bool Enabled { get; init; }

    [Range(1, long.MaxValue)]
    public long? MaxBytes { get; init; }

    public string? ParserName { get; init; }
}

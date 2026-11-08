using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Knowledge.Parsing;

public sealed class ParsingOptions
{
    public const string SectionName = "Hemou:Parsing";

    [Range(2, 100)]
    public int HeaderFooterMinPages { get; init; } = 3;

    [Range(0.1, 1.0)]
    public double HeaderFooterRepeatThreshold { get; init; } = 0.6;
}

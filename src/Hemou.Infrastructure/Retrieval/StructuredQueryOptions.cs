using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Retrieval;

public sealed class StructuredQueryOptions
{
    public const string SectionName = "Hemou:Retrieval:StructuredQuery";

    [Range(1, 500)]
    public int MaxRows { get; init; } = 50;
}

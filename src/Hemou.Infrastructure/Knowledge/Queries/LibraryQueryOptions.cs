using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Knowledge.Queries;

public sealed class LibraryQueryOptions
{
    public const string SectionName = "Hemou:Knowledge:Library";

    [Range(1, 200)]
    public int DefaultPageSize { get; init; } = 20;

    [Range(1, 500)]
    public int MaxPageSize { get; init; } = 100;
}

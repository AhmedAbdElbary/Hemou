namespace Hemou.Application.Retrieval.Contracts;

public sealed record ChunkLocatorDto(
    int? PageNumber = null,
    int? StartLine = null,
    int? EndLine = null,
    string? SectionPath = null,
    int? CharOffset = null,
    int? Length = null);

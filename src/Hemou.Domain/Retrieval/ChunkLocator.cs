namespace Hemou.Domain.Retrieval;

public sealed record ChunkLocator(
    int? PageNumber = null,
    int? StartLine = null,
    int? EndLine = null,
    string? SectionPath = null,
    int? CharOffset = null,
    int? Length = null,
    double? BboxLeft = null,
    double? BboxBottom = null,
    double? BboxRight = null,
    double? BboxTop = null);

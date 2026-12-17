namespace Hemou.Domain.Knowledge.Parsing;

public sealed record BlockLocator(
    int? PageNumber = null,
    int? StartLine = null,
    int? EndLine = null,
    string? SectionPath = null,
    int? CharOffset = null,
    int? Length = null);

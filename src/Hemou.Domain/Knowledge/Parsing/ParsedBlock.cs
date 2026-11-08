namespace Hemou.Domain.Knowledge.Parsing;

public sealed record ParsedBlock(
    ParsedBlockKind Kind,
    string Text,
    BlockLocator Locator,
    int? HeadingLevel = null,
    string? SectionPath = null);

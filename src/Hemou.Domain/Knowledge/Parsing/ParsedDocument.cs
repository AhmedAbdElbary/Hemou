namespace Hemou.Domain.Knowledge.Parsing;

public sealed record ParsedDocument(
    IReadOnlyList<ParsedBlock> Blocks,
    IReadOnlyDictionary<string, string> Attributes,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<PageLayout> Pages,
    int PageCount);

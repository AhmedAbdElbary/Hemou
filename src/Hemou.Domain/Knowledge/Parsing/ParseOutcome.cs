namespace Hemou.Domain.Knowledge.Parsing;

public sealed record ParseOutcome(
    ParseStatus Status,
    ParsedDocument? Document,
    string? ErrorMessage)
{
    public static ParseOutcome Parsed(ParsedDocument document) =>
        new(ParseStatus.Parsed, document, null);

    public static ParseOutcome NeedsOcr(ParsedDocument? document = null) =>
        new(ParseStatus.NeedsOcr, document, null);

    public static ParseOutcome Failed(string errorMessage) =>
        new(ParseStatus.Failed, null, errorMessage);
}

namespace Hemou.CorpusGenerator;

public sealed record CorpusFileEntry(
    string RelativePath,
    string ExpectedDocumentType,
    string? TitleBlockTemplateId,
    IReadOnlyDictionary<string, string> Metadata,
    IReadOnlyList<CorpusFieldZone> FieldZones);

namespace Hemou.Application.Retrieval.Contracts;

public sealed record StructuredMetadataRowDto(
    Guid DocumentId,
    string Title,
    string DocumentType,
    string? RevisionLabel,
    bool IsCurrentRevision,
    string Source,
    IReadOnlyDictionary<string, string> Metadata,
    IReadOnlyList<StructuredEvidenceDto> Evidence);

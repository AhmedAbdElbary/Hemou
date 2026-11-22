namespace Hemou.Application.Retrieval.Contracts;

public sealed record DocumentMetadataProjectionInput(
    Guid DocumentId,
    string Source,
    string Title,
    string DocumentType,
    string? RevisionLabel,
    bool IsCurrentRevision,
    IReadOnlyCollection<string> AllowedPrincipals,
    IReadOnlyDictionary<string, string> Metadata);

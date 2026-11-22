namespace Hemou.Application.Retrieval.Contracts;

public sealed record RetrievalFilterDto(
    string? DocumentType = null,
    string? Source = null,
    bool IncludeSuperseded = false,
    IReadOnlyDictionary<string, string>? MetadataPredicates = null);

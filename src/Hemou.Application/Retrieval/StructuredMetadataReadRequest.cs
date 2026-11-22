using Hemou.Domain.Retrieval;

namespace Hemou.Application.Retrieval;

public sealed record StructuredMetadataReadRequest(
    string? DocumentType,
    IReadOnlyList<MetadataFilterPredicate> Predicates,
    IReadOnlyCollection<string> CallerPrincipals,
    string? Source,
    bool IncludeSuperseded,
    DateOnly ReferenceDate,
    int MaxRows);

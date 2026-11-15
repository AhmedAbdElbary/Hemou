using Mediator;

namespace Hemou.Application.Retrieval.Contracts;

public sealed record StructuredMetadataQuery(
    string? DocumentType,
    IReadOnlyList<StructuredMetadataPredicateDto> Predicates,
    IReadOnlyCollection<string> CallerPrincipals,
    string? Source = null,
    bool IncludeSuperseded = false,
    DateOnly? ReferenceDate = null) : IQuery<StructuredMetadataResult>;

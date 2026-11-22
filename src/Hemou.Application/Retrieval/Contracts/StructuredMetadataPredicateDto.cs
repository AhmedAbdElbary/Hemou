namespace Hemou.Application.Retrieval.Contracts;

public sealed record StructuredMetadataPredicateDto(
    string FieldName,
    string Operator,
    string Value);

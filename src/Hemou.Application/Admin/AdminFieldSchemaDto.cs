namespace Hemou.Application.Admin;

public sealed record AdminFieldSchemaDto(
    string Name,
    string DataType,
    bool Required,
    string? ValidationRegex,
    bool IsPersonalData,
    string? NormalizerKey = null,
    string? ValidatorKey = null);

namespace Hemou.Domain.Knowledge.Intelligence;

public sealed record FieldSchemaDefinition(
    string Name,
    FieldDataType DataType,
    bool Required,
    string? ValidatorKey,
    string? NormalizerKey,
    bool IsPersonalData,
    string? ValidationRegex = null);

namespace Hemou.Infrastructure.Admin;

public sealed record AdminFieldSchemaDto(
    string Name,
    string DataType,
    bool Required,
    string? ValidationRegex,
    bool IsPersonalData);

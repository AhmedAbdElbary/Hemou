using Hemou.Domain.Knowledge.Intelligence;

namespace Hemou.Infrastructure.Knowledge.Intelligence;

public sealed class FieldSchemaOptions
{
    public string Name { get; init; } = string.Empty;

    public FieldDataType DataType { get; init; } = FieldDataType.String;

    public bool Required { get; init; }

    public string? ValidatorKey { get; init; }

    public string? NormalizerKey { get; init; }

    public bool IsPersonalData { get; init; }
}

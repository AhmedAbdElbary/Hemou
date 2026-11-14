namespace Hemou.Infrastructure.Knowledge.Intelligence;

public sealed class TitleBlockZoneOptions
{
    public string FieldName { get; init; } = string.Empty;

    public double NormalizedLeft { get; init; }

    public double NormalizedBottom { get; init; }

    public double NormalizedRight { get; init; }

    public double NormalizedTop { get; init; }
}

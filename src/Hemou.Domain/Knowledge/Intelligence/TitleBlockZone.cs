namespace Hemou.Domain.Knowledge.Intelligence;

public sealed record TitleBlockZone(
    string FieldName,
    double NormalizedLeft,
    double NormalizedBottom,
    double NormalizedRight,
    double NormalizedTop);

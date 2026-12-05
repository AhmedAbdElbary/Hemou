namespace Hemou.Infrastructure.Admin;

public sealed record AdminTemplateZoneDto(
    string FieldName,
    double NormalizedLeft,
    double NormalizedBottom,
    double NormalizedRight,
    double NormalizedTop);

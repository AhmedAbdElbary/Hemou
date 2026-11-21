namespace Hemou.MockInternalApi;

public sealed record AssetRecord(
    string Tag,
    string Name,
    string Category,
    string Area,
    string Status,
    string Manufacturer,
    string DesignPressure,
    string DesignFlowRate,
    DateOnly LastInspectionDate);

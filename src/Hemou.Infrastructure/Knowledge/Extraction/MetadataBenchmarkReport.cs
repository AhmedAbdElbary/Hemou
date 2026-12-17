namespace Hemou.Infrastructure.Knowledge.Extraction;

public sealed record MetadataBenchmarkReport(
    IReadOnlyList<FieldAccuracySummary> PerField,
    double OverallAccuracy,
    double MinimumFieldAccuracy);

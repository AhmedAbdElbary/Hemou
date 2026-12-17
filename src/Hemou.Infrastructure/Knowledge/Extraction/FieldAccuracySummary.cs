namespace Hemou.Infrastructure.Knowledge.Extraction;

public sealed record FieldAccuracySummary(
    string FieldName,
    int TotalExpected,
    int Matched,
    double Accuracy);

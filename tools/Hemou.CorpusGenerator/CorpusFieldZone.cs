namespace Hemou.CorpusGenerator;

public sealed record CorpusFieldZone(
    string FieldName,
    int Page,
    double NormalizedLeft,
    double NormalizedBottom,
    double NormalizedRight,
    double NormalizedTop);

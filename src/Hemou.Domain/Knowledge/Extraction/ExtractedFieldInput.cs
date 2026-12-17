namespace Hemou.Domain.Knowledge.Extraction;

public sealed record ExtractedFieldInput(
    string FieldName,
    string Value,
    string? NormalizedValue,
    double Confidence,
    ExtractionMethod Method,
    int Page,
    BoundingBox? Bbox,
    bool IsPersonalData);

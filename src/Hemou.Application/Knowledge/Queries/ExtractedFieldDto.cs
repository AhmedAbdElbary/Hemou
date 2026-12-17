using Hemou.Domain.Knowledge.Extraction;

namespace Hemou.Application.Knowledge.Queries;

public sealed record ExtractedFieldDto(
    Guid Id,
    string FieldName,
    string Value,
    string? NormalizedValue,
    double Confidence,
    string Method,
    int Page,
    double? PageWidthPdfUnits,
    double? PageHeightPdfUnits,
    BoundingBox? Bbox,
    bool IsPersonalData,
    bool IsHumanCorrected,
    string? CorrectedBy,
    DateTimeOffset? CorrectedAtUtc,
    int Version,
    string ExtractorVersion);

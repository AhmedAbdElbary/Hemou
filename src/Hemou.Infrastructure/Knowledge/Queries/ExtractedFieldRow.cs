namespace Hemou.Infrastructure.Knowledge.Queries;

internal sealed class ExtractedFieldRow
{
    public Guid Id { get; init; }
    public string FieldName { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public string? NormalizedValue { get; init; }
    public double Confidence { get; init; }
    public string Method { get; init; } = string.Empty;
    public int Page { get; init; }
    public double? PageWidthPdfUnits { get; init; }
    public double? PageHeightPdfUnits { get; init; }
    public string? BboxJson { get; init; }
    public bool IsPersonalData { get; init; }
    public bool IsHumanCorrected { get; init; }
    public string? CorrectedBy { get; init; }
    public DateTime? CorrectedAtUtc { get; init; }
    public int Version { get; init; }
    public string ExtractorVersion { get; init; } = string.Empty;
}

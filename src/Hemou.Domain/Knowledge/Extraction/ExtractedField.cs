using Hemou.SharedKernel;

namespace Hemou.Domain.Knowledge.Extraction;

public sealed class ExtractedField : Entity<Guid>
{
    private ExtractedField() : base(Guid.Empty)
    {
        FieldName = string.Empty;
        Value = string.Empty;
        Bbox = default!;
        ExtractorVersion = string.Empty;
    }

    private ExtractedField(
        Guid id,
        Guid documentId,
        string fieldName,
        string value,
        string? normalizedValue,
        double confidence,
        ExtractionMethod method,
        int page,
        BoundingBox bbox,
        bool isPersonalData,
        string extractorVersion,
        DateTimeOffset nowUtc) : base(id)
    {
        DocumentId = documentId;
        FieldName = fieldName;
        Value = value;
        NormalizedValue = normalizedValue;
        Confidence = confidence;
        Method = method;
        Page = page;
        PageWidthPdfUnits = bbox.PageWidthPdfUnits;
        PageHeightPdfUnits = bbox.PageHeightPdfUnits;
        Bbox = bbox;
        IsPersonalData = isPersonalData;
        IsHumanCorrected = false;
        Version = 1;
        ExtractorVersion = extractorVersion;
        CreatedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    public Guid DocumentId { get; private set; }
    public string FieldName { get; private set; }
    public string Value { get; private set; }
    public string? NormalizedValue { get; private set; }
    public double Confidence { get; private set; }
    public ExtractionMethod Method { get; private set; }
    public int Page { get; private set; }
    public double PageWidthPdfUnits { get; private set; }
    public double PageHeightPdfUnits { get; private set; }
    public BoundingBox Bbox { get; private set; }
    public bool IsPersonalData { get; private set; }
    public bool IsHumanCorrected { get; private set; }
    public string? CorrectedBy { get; private set; }
    public DateTimeOffset? CorrectedAtUtc { get; private set; }
    public int Version { get; private set; }
    public string ExtractorVersion { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static ExtractedField Create(
        Guid id,
        Guid documentId,
        ExtractedFieldInput input,
        string extractorVersion,
        DateTimeOffset nowUtc)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Field Id cannot be empty.", nameof(id));
        if (documentId == Guid.Empty)
            throw new ArgumentException("DocumentId cannot be empty.", nameof(documentId));
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.FieldName);
        ArgumentException.ThrowIfNullOrWhiteSpace(extractorVersion);

        return new ExtractedField(
            id,
            documentId,
            input.FieldName.Trim(),
            input.Value,
            input.NormalizedValue,
            Math.Clamp(input.Confidence, 0.0, 1.0),
            input.Method,
            Math.Max(1, input.Page),
            input.Bbox,
            input.IsPersonalData,
            extractorVersion.Trim(),
            nowUtc);
    }

    public void UpdateFromExtraction(
        ExtractedFieldInput input,
        string extractorVersion,
        DateTimeOffset nowUtc)
    {
        if (IsHumanCorrected)
            throw new InvalidOperationException($"Field '{FieldName}' has been human-corrected and cannot be overwritten by automated extraction.");

        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(extractorVersion);

        Value = input.Value;
        NormalizedValue = input.NormalizedValue;
        Confidence = Math.Clamp(input.Confidence, 0.0, 1.0);
        Method = input.Method;
        Page = Math.Max(1, input.Page);
        PageWidthPdfUnits = input.Bbox.PageWidthPdfUnits;
        PageHeightPdfUnits = input.Bbox.PageHeightPdfUnits;
        Bbox = input.Bbox;
        IsPersonalData = input.IsPersonalData;
        ExtractorVersion = extractorVersion.Trim();
        UpdatedAtUtc = nowUtc;
        Version++;
    }

    public void ApplyHumanCorrection(
        string correctedValue,
        string? normalizedValue,
        string correctedBy,
        DateTimeOffset nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(correctedValue);
        ArgumentException.ThrowIfNullOrWhiteSpace(correctedBy);

        Value = correctedValue.Trim();
        NormalizedValue = normalizedValue?.Trim();
        Confidence = 1.0;
        IsHumanCorrected = true;
        CorrectedBy = correctedBy.Trim();
        CorrectedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
        Version++;
    }
}

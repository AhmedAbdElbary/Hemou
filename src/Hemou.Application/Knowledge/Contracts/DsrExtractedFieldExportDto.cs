namespace Hemou.Application.Knowledge.Contracts;

public sealed record DsrExtractedFieldExportDto(
    string FieldName,
    string Value,
    string? NormalizedValue,
    bool IsPersonalData,
    string? CorrectedBy);

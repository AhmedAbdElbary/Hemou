namespace Hemou.Application.Knowledge.Contracts;

public sealed record DsrDocumentExportDto(
    Guid Id,
    string Source,
    string Title,
    string FileName,
    string DocumentType,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<DsrExtractedFieldExportDto> PersonalDataFields);

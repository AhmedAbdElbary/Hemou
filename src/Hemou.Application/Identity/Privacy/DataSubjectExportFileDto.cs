namespace Hemou.Application.Identity.Privacy;

public sealed record DataSubjectExportFileDto(
    string FileName,
    string ContentType,
    string JsonContent);

namespace Hemou.Application.Knowledge;

public sealed record UploadDocumentResult(
    Guid JobId,
    Guid DocumentId,
    string FileName,
    string DetectedMimeType,
    string DeclaredExtension,
    string DetectedFormat,
    string Status);

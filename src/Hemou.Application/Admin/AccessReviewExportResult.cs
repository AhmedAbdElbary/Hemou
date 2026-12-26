namespace Hemou.Application.Admin;

public sealed record AccessReviewExportResult(
    string ContentType,
    string FileName,
    string Content);

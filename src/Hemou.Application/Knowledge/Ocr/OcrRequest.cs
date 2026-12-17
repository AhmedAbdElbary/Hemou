namespace Hemou.Application.Knowledge.Ocr;

public sealed record OcrRequest(
    string FileName,
    string MimeType,
    int PageCount = 1,
    IReadOnlyList<string>? Languages = null);

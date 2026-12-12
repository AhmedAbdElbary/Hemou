namespace Hemou.Application.Knowledge.Ocr;

public sealed record OcrResult(
    bool Succeeded,
    bool IsDisabled,
    IReadOnlyList<OcrPageText> Pages,
    string? ErrorMessage)
{
    public static OcrResult Disabled() =>
        new(false, true, [], "OCR is disabled.");

    public static OcrResult Success(IReadOnlyList<OcrPageText> pages) =>
        new(true, false, pages, null);

    public static OcrResult Failed(string errorMessage) =>
        new(false, false, [], errorMessage);
}

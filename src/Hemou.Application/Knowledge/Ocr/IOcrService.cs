namespace Hemou.Application.Knowledge.Ocr;

public interface IOcrService
{
    bool IsEnabled { get; }

    Task<OcrResult> RecognizeAsync(
        Stream content,
        OcrRequest request,
        CancellationToken cancellationToken = default);
}

using Hemou.Application.Knowledge.Ocr;

namespace Hemou.Infrastructure.Knowledge.Ocr;

internal sealed record OcrHttpResponse(string? Text, IReadOnlyList<OcrPageText>? Pages);

using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Knowledge.Ocr;

public sealed class OcrOptions
{
    public const string SectionName = "Hemou:Ocr";

    public bool Enabled { get; init; }

    public string Provider { get; init; } = "TesseractHttp";

    public string Endpoint { get; init; } = "http://127.0.0.1:8884";

    [Range(1, 16)]
    public int Concurrency { get; init; } = 1;

    [Range(1, 300)]
    public int PerPageTimeoutSeconds { get; init; } = 30;

    [Range(1, 3600)]
    public int PerDocumentTimeoutSeconds { get; init; } = 180;

    [Range(1_000, 200_000_000)]
    public long MaxPixels { get; init; } = 25_000_000;

    [Range(1, 5000)]
    public int MaxPages { get; init; } = 100;

    public string[] Languages { get; init; } = ["eng"];
}

namespace Hemou.Infrastructure.Security;

public sealed class ExternalAiOptions
{
    public const string SectionName = "Hemou:ExternalAi";

    public bool AllowInsecureLoopbackForDevelopment { get; init; }
    public string[] AllowedHosts { get; init; } = [];
    public int TimeoutSeconds { get; init; } = 60;
    public long MaxResponseBytes { get; init; } = 16 * 1024 * 1024;
    public bool UseProxy { get; init; } = true;

    // Docker Compose service/container names of the bundled offline Ollama and Tesseract OCR services.
    public string[] TrustedLocalHosts { get; init; } = ["ollama", "hemou-ollama", "ocr", "hemou-ocr"];
}

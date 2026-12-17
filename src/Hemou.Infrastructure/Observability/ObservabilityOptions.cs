using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Observability;

public sealed class ObservabilityOptions
{
    public const string SectionName = "Hemou:Observability";

    public string ServiceName { get; set; } = "hemou-api";

    public string? OtlpEndpoint { get; set; }

    public bool EnableConsoleExporter { get; set; }

    [Range(0.0, 1.0)]
    public double SampleRatio { get; set; } = 1.0;

    public bool CaptureGenAiContent { get; set; }
}

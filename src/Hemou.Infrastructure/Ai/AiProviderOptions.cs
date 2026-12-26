using System.ComponentModel.DataAnnotations;
using Hemou.Infrastructure.Deployment;

namespace Hemou.Infrastructure.Ai;

public sealed class AiProviderOptions
{
    public const string SectionName = "Hemou:Ai";

    [Required] public string Provider { get; init; } = string.Empty;
    public string ChatProvider { get; init; } = "Ollama";
    public AiHostingMode HostingMode { get; init; } = AiHostingMode.Ollama;
    [Required, Url] public string Endpoint { get; init; } = string.Empty;
    public string? ApiKey { get; init; }
    public string? DeploymentName { get; init; }
    public string ApiVersion { get; init; } = "2024-10-21";
    [Range(1, 600)] public int RequestTimeoutSeconds { get; init; } = 60;
    [Required] public string ChatModel { get; init; } = string.Empty;
    [Required] public string EmbeddingModel { get; init; } = string.Empty;
    [Range(1, 8192)] public int EmbeddingDimensions { get; init; }
    [Range(0.0, 2.0)] public float Temperature { get; init; }
}
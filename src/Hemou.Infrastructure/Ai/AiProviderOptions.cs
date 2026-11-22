using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Ai;

public sealed class AiProviderOptions
{
    public const string SectionName = "Hemou:Ai";

    [Required] public string Provider { get; init; } = string.Empty;
    public string ChatProvider { get; init; } = "Ollama";
    [Required, Url] public string Endpoint { get; init; } = string.Empty;
    [Required] public string ChatModel { get; init; } = string.Empty;
    [Required] public string EmbeddingModel { get; init; } = string.Empty;
    [Range(1, 8192)] public int EmbeddingDimensions { get; init; }
    [Range(0.0, 2.0)] public float Temperature { get; init; }
}
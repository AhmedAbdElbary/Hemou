using System.ComponentModel.DataAnnotations;

namespace Hemou.Api.Configuration;

public sealed class ChatSettings
{
    public const string SectionName = "Hemou:Chat";

    [Required] public string SystemPrompt { get; init; } = string.Empty;
    [Range(1, 100_000)] public int MaxMessageLength { get; init; }
}
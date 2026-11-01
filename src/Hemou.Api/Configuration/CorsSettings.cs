using System.ComponentModel.DataAnnotations;

namespace Hemou.Api.Configuration;

public sealed class CorsSettings
{
    public const string SectionName = "Hemou:Cors";

    [MinLength(1)] public string[] AllowedOrigins { get; init; } = [];
}
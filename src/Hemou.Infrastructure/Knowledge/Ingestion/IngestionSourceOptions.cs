using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class IngestionSourceOptions
{
    [Required]
    public string Name { get; init; } = string.Empty;

    public string Kind { get; init; } = "LocalFolder";

    [Required]
    public string RootPath { get; init; } = string.Empty;

    [Required]
    public string IndexProfile { get; init; } = "docs";

    public string[] AllowedPrincipals { get; init; } = [];
}

using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Persistence;

public sealed class DatabaseOptions
{
    public const string SectionName = "ConnectionStrings";

    [Required(ErrorMessage = "ConnectionStrings:Hemou is required. Configure it via user-secrets or environment variables (ConnectionStrings__Hemou).")]
    public string Hemou { get; init; } = string.Empty;
}

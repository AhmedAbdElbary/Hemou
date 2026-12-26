namespace Hemou.Infrastructure.Security;

public sealed class SecretOptions
{
    public const string SectionName = "Hemou:Secrets";

    public string Directory { get; init; } = "/run/secrets";
}

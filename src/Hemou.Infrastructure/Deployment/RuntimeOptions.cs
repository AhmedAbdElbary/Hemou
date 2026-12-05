using Microsoft.Extensions.Configuration;

namespace Hemou.Infrastructure.Deployment;

public sealed class RuntimeOptions
{
    public const string SectionName = "Hemou:Runtime";

    public RuntimeRole Role { get; set; } = RuntimeRole.All;

    public bool RunsApi => Role is RuntimeRole.Api or RuntimeRole.All;

    public bool RunsWorker => Role is RuntimeRole.Worker or RuntimeRole.All;

    public static RuntimeRole ResolveRole(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var raw = configuration[$"{SectionName}:{nameof(Role)}"];
        if (string.IsNullOrWhiteSpace(raw))
            return RuntimeRole.All;

        if (Enum.TryParse<RuntimeRole>(raw.Trim(), ignoreCase: true, out var role) &&
            Enum.IsDefined(role))
        {
            return role;
        }

        throw new InvalidOperationException(
            $"Invalid runtime role '{raw}' in '{SectionName}:{nameof(Role)}'. Expected one of: All, Api, Worker.");
    }

    public static RuntimeOptions FromConfiguration(IConfiguration configuration) =>
        new() { Role = ResolveRole(configuration) };
}

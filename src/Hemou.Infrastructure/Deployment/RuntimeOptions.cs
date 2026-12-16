using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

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

        return raw.Trim() switch
        {
            var value when string.Equals(value, nameof(RuntimeRole.All), StringComparison.OrdinalIgnoreCase) => RuntimeRole.All,
            var value when string.Equals(value, nameof(RuntimeRole.Api), StringComparison.OrdinalIgnoreCase) => RuntimeRole.Api,
            var value when string.Equals(value, nameof(RuntimeRole.Worker), StringComparison.OrdinalIgnoreCase) => RuntimeRole.Worker,
            _ => throw new InvalidOperationException(
                $"Invalid runtime role '{raw}' in '{SectionName}:{nameof(Role)}'. Expected one of: All, Api, Worker.")
        };
    }

    public static RuntimeOptions FromConfiguration(IConfiguration configuration) =>
        new() { Role = ResolveRole(configuration) };

    public static RuntimeOptions ResolveOrGetRegistered(
        IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        for (var i = 0; i < services.Count; i++)
        {
            if (services[i].ServiceType == typeof(RuntimeOptions) &&
                services[i].ImplementationInstance is RuntimeOptions existing)
            {
                return existing;
            }
        }

        var resolved = FromConfiguration(configuration);
        var resolvedRole = resolved.Role;

        services.AddSingleton(resolved);
        services.AddOptions<RuntimeOptions>()
            .Configure(options => options.Role = resolvedRole)
            .ValidateOnStart();
        services.TryAddSingleton<IValidateOptions<RuntimeOptions>, RuntimeOptionsValidator>();

        return resolved;
    }
}

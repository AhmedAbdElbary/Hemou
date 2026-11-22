using Hemou.Application.Workflow;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Workflow;

public sealed class ConfiguredToolsSettingsProvider(IOptions<ToolsOptions> options)
    : IToolsSettingsProvider
{
    public ToolsSettings GetSettings()
    {
        var opts = options.Value;
        return new ToolsSettings(
            opts.InternalApiBaseUrl,
            opts.TimeoutSeconds,
            opts.RateLimitPerMinute,
            opts.EnabledTools,
            opts.TokenForwardingMode,
            opts.TargetAudience);
    }
}

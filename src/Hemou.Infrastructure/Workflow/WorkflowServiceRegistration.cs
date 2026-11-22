using Hemou.Application.Workflow;
using Hemou.Application.Workflow.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Workflow;

public static class WorkflowServiceRegistration
{
    public static IServiceCollection AddHemouWorkflow(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<ToolsOptions>()
            .Bind(configuration.GetSection(ToolsOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<WorkflowsOptions>()
            .Bind(configuration.GetSection(WorkflowsOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IToolsSettingsProvider, ConfiguredToolsSettingsProvider>();
        services.AddSingleton<InMemoryToolRegistry>();
        services.AddSingleton<IToolRegistry>(sp => sp.GetRequiredService<InMemoryToolRegistry>());
        services.AddSingleton<IReadToolCatalog>(sp => sp.GetRequiredService<InMemoryToolRegistry>());
        services.AddSingleton<JsonSchemaToolArgumentValidator>();
        services.AddSingleton<IToolArgumentValidator>(sp => sp.GetRequiredService<JsonSchemaToolArgumentValidator>());
        services.AddHostedService<ToolSchemaStartupValidator>();
        services.AddSingleton<IUserToolRateLimiter, SlidingWindowUserToolRateLimiter>();

        var mode = configuration.GetSection(ToolsOptions.SectionName)
            .GetValue<string>(nameof(ToolsOptions.TokenForwardingMode)) ?? "PassThrough";

        if (string.Equals(mode, "Rfc8693", StringComparison.OrdinalIgnoreCase))
            services.AddHttpClient<IUserTokenExchangeStrategy, Rfc8693TokenExchangeStrategy>();
        else
            services.AddSingleton<IUserTokenExchangeStrategy, PassThroughTokenExchangeStrategy>();

        services.AddHttpClient<MockInternalApiClient>((sp, client) =>
        {
            var opts = sp.GetRequiredService<IOptions<ToolsOptions>>().Value;
            client.BaseAddress = new Uri(opts.InternalApiBaseUrl);
        });

        services.AddScoped<IReadToolExecutor, GetAssetDetailsTool>();
        services.AddScoped<IReadToolExecutor, ListWorkOrdersTool>();
        services.AddScoped<IReadToolExecutor, GetChangeRequestTool>();
        services.AddScoped<CreateChangeRequestTool>();
        services.AddScoped<UpdateWorkOrderTool>();

        return services;
    }
}

using Hemou.Application.Conversation;
using Hemou.Application.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Security;

public static class SecurityServiceRegistration
{
    public static IServiceCollection AddHemouGuardrails(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<GuardrailsOptions>()
            .Bind(configuration.GetSection(GuardrailsOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IPromptGuardrail, InputOutputPromptGuardrail>();
        services.AddHemouSecrets(configuration);
        services.AddHemouExternalAiSecurity(configuration);
        return services;
    }

    public static IServiceCollection AddHemouSecrets(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<SecretOptions>()
            .Bind(configuration.GetSection(SecretOptions.SectionName));

        services.TryAddSingleton<ISecretResolver, SecretReferenceResolver>();
        return services;
    }

    public static IServiceCollection AddHemouExternalAiSecurity(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<ExternalAiOptions>()
            .Bind(configuration.GetSection(ExternalAiOptions.SectionName));

        services.TryAddSingleton<ExternalEndpointValidator>();
        services.TryAddSingleton<IExternalEndpointValidator>(sp => sp.GetRequiredService<ExternalEndpointValidator>());
        services.TryAddSingleton<IVerifiedLocalAiProviderPolicy, VerifiedLocalAiProviderPolicy>();
        services.TryAddSingleton<ExternalAiEgressPolicy>();
        services.TryAddTransient<ExternalAiGuardHandler>();

        services.AddHttpClient(ExternalAiHttpClientFactory.ClientName, (sp, client) =>
            {
                var opts = sp.GetRequiredService<IOptions<ExternalAiOptions>>().Value;
                client.Timeout = TimeSpan.FromSeconds(Math.Clamp(opts.TimeoutSeconds, 1, 600));
                if (opts.MaxResponseBytes > 0)
                    client.MaxResponseContentBufferSize = opts.MaxResponseBytes;
            })
            .ConfigurePrimaryHttpMessageHandler(sp =>
                ExternalAiHttpClientFactory.CreatePrimaryHandler(
                    sp.GetRequiredService<ExternalEndpointValidator>(),
                    sp.GetRequiredService<IOptions<ExternalAiOptions>>()))
            .AddHttpMessageHandler<ExternalAiGuardHandler>();

        return services;
    }
}

using Hemou.Application.Conversation;
using Hemou.Application.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
}

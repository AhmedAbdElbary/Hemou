using Hemou.Application.Conversation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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
        return services;
    }
}

using Hemou.Application.Knowledge.Intelligence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Intelligence;

public static class KnowledgeIntelligenceServiceRegistration
{
    public static IServiceCollection AddHemouKnowledgeIntelligence(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<DocumentTypeRegistryOptions>()
            .Bind(configuration.GetSection(DocumentTypeRegistryOptions.SectionName))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<DocumentTypeRegistryOptions>, DocumentTypeRegistryOptionsValidator>();
        services.AddSingleton<IDocumentTypeRegistry, ConfiguredDocumentTypeRegistry>();

        return services;
    }
}

using Hemou.Application.Knowledge.Formats;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Knowledge.Formats;

public static class KnowledgeFormatsServiceRegistration
{
    public static IServiceCollection AddHemouKnowledgeFormats(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<FormatRegistryOptions>()
            .Bind(configuration.GetSection(FormatRegistryOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IContentSniffer, MagicByteContentSniffer>();
        services.AddSingleton<IFormatRegistry, ConfiguredFormatRegistry>();

        return services;
    }
}

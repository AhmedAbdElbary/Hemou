using Hemou.Domain.Knowledge.Chunking;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Knowledge.Chunking;

public static class KnowledgeChunkingServiceRegistration
{
    public static IServiceCollection AddHemouKnowledgeChunking(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<TokenCounterOptions>()
            .Bind(configuration.GetSection(TokenCounterOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<ITokenCounter, CharsPerTokenTokenCounter>();
        services.AddSingleton<IDocumentClassifier, GenericDocumentClassifier>();
        services.AddSingleton<IDocumentChunker, StructureAwareChunker>();
        services.AddSingleton<IChunkerRegistry, ChunkerRegistry>();

        return services;
    }
}

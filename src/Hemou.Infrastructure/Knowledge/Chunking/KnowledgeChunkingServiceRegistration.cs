using Hemou.Domain.Knowledge.Chunking;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
        services.TryAddSingleton<IDocumentClassifier, GenericDocumentClassifier>();
        services.AddSingleton<IDocumentChunker, StructureAwareChunker>();
        services.AddSingleton<IDocumentChunker, DrawingChunker>();
        services.AddSingleton<IDocumentChunker, SpecificationClauseChunker>();
        services.AddSingleton<IDocumentChunker, CertificateChunker>();
        services.AddSingleton<IChunkerRegistry, ChunkerRegistry>();

        return services;
    }
}

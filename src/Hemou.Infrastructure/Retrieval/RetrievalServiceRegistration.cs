using Hemou.Application.Retrieval;
using Hemou.Application.Retrieval.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Retrieval;

public static class RetrievalServiceRegistration
{
    public static IServiceCollection AddHemouRetrieval(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<IndexProfileOptions>()
            .Bind(configuration.GetSection(IndexProfileOptions.SectionName))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<IndexProfileOptions>, IndexProfileOptionsValidator>();

        services.AddOptions<RetrievalOptions>()
            .Bind(configuration.GetSection(RetrievalOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<EmbeddingBatchOptions>()
            .Bind(configuration.GetSection(EmbeddingBatchOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IIndexProfileProvider, ConfiguredIndexProfileProvider>();
        services.AddSingleton<IRetrievalSettingsProvider, ConfiguredRetrievalSettingsProvider>();
        services.AddSingleton<IBatchEmbeddingService, BatchEmbeddingService>();
        services.AddScoped<IRetrievalProjectionWriter, PostgresRetrievalProjectionWriter>();
        services.AddScoped<IRetrievalChunkReader, PostgresRetrievalChunkReader>();
        services.AddScoped<IHybridSearchReadStore, PostgresHybridSearchReadStore>();

        return services;
    }
}

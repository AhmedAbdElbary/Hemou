using Hemou.Application.Retrieval;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Backplane;
using Hemou.Infrastructure.Caching;
using Hemou.Infrastructure.Deployment;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Resilience;
using Hemou.Infrastructure.Retrieval.Reranking;
using Microsoft.Extensions.AI;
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
        var runtime = RuntimeOptions.ResolveOrGetRegistered(services, configuration);
        services.AddOptions<IndexProfileOptions>()
            .Bind(configuration.GetSection(IndexProfileOptions.SectionName))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<IndexProfileOptions>, IndexProfileOptionsValidator>();

        services.AddOptions<RetrievalOptions>()
            .Bind(configuration.GetSection(RetrievalOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<StructuredQueryOptions>()
            .Bind(configuration.GetSection(StructuredQueryOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<RerankerOptions>()
            .Bind(configuration.GetSection(RerankerOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<QueryRouterOptions>()
            .Bind(configuration.GetSection(QueryRouterOptions.SectionName))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<QueryRouterOptions>, QueryRouterOptionsValidator>();

        services.AddOptions<GraphRagOptions>()
            .Bind(configuration.GetSection(GraphRagOptions.SectionName))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<GraphRagOptions>, GraphRagOptionsValidator>();

        services.AddOptions<EmbeddingBatchOptions>()
            .Bind(configuration.GetSection(EmbeddingBatchOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IIndexProfileProvider, ConfiguredIndexProfileProvider>();
        services.AddSingleton<IRetrievalSettingsProvider, ConfiguredRetrievalSettingsProvider>();
        services.AddSingleton<BatchEmbeddingService>();
        services.AddSingleton<IBatchEmbeddingService>(sp => new BoundedEmbeddingCache(
            sp.GetRequiredService<BatchEmbeddingService>(),
            sp.GetRequiredService<IIndexProfileProvider>(),
            sp.GetRequiredService<IOptions<CachingOptions>>(),
            sp.GetService<HemouResiliencePipelines>()));
        services.AddSingleton<ICrossEncoderScorer, OnnxCrossEncoderScorer>();
        services.AddSingleton<IReranker, OnnxCrossEncoderReranker>();
        if (runtime.RunsApi)
            services.AddHostedService<RerankerStartupValidator>();
        services.AddScoped<IQueryRouter, RuleAndLlmQueryRouter>();
        services.AddScoped<IGraphRagExpander, GraphRagExpander>();
        services.AddScoped<PostgresRetrievalProjectionWriter>();
        services.AddScoped<IRetrievalProjectionWriter>(sp =>
        {
            var writer = sp.GetRequiredService<PostgresRetrievalProjectionWriter>();
            var cache = sp.GetService<IRetrievalCache>();
            var epochStore = sp.GetService<IRetrievalCacheEpochStore>();
            return cache is null && epochStore is null
                ? writer
                : new CacheInvalidatingRetrievalProjectionWriter(
                    writer,
                    cache,
                    sp.GetService<IDbSession>(),
                    epochStore);
        });
        services.AddScoped<ICodeProjectionWriter, PostgresCodeProjectionWriter>();
        services.AddScoped<IRetrievalDsrRedactor, PostgresRetrievalDsrRedactor>();
        services.AddScoped<IOutboxConsumer, CodeKnowledgeOutboxConsumer>();
        services.AddScoped<IOutboxConsumer, ApiContractsOutboxConsumer>();
        services.AddScoped<IRetrievalChunkReader, PostgresRetrievalChunkReader>();
        services.AddScoped<IHybridSearchReadStore, PostgresHybridSearchReadStore>();
        services.AddScoped<IMetadataQueryReadStore, PostgresMetadataQueryReadStore>();
        services.AddScoped<PostgresChunkAclVerifier>();
        services.AddScoped<IChunkAclVerifier, CompositeCitationAclVerifier>();

        return services;
    }
}

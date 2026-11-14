using Hemou.Domain.Knowledge.Chunking;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Knowledge.Classification;

public static class KnowledgeClassificationServiceRegistration
{
    public static IServiceCollection AddHemouKnowledgeClassification(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<ClassificationOptions>()
            .Bind(configuration.GetSection(ClassificationOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<RuleBasedClassifier>();
        services.AddSingleton<FeatureScoringClassifier>();
        services.AddSingleton<LlmFallbackClassifier>();
        services.AddSingleton<IDocumentClassifier, LayeredDocumentClassifier>();

        return services;
    }
}

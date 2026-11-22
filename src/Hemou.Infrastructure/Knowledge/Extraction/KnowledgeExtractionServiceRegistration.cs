using Hemou.Application.Knowledge.Extraction;
using Hemou.Domain.Knowledge.Review;
using Hemou.Infrastructure.Knowledge.Review;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Extraction;

public static class KnowledgeExtractionServiceRegistration
{
    public static IServiceCollection AddHemouKnowledgeExtraction(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<ExtractionOptions>()
            .Bind(configuration.GetSection(ExtractionOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton(sp => sp.GetRequiredService<IOptions<ExtractionOptions>>().Value);
        services.AddSingleton<FieldValidatorRegistry>();
        services.AddSingleton<ZoneTemplateExtractor>();
        services.AddSingleton<LabelPositionExtractor>();
        services.AddSingleton<SpecHeaderFooterExtractor>();
        services.AddSingleton<CertificateFieldExtractor>();
        services.AddSingleton<LlmRegionFallbackExtractor>();
        services.AddSingleton<IMetadataExtractor, LayeredMetadataExtractor>();
        services.AddScoped<IReviewItemRepository, EfReviewItemRepository>();

        return services;
    }
}

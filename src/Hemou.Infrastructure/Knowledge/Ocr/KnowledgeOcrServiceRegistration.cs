using Hemou.Application.Knowledge.Ocr;
using Hemou.Application.Knowledge.Parsing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Ocr;

public static class KnowledgeOcrServiceRegistration
{
    public static IServiceCollection AddHemouKnowledgeOcr(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<OcrOptions>()
            .Bind(configuration.GetSection(OcrOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<OcrOptions>, OcrOptionsValidator>();

        services.AddHttpClient<HttpOcrService>();
        services.AddSingleton<IOcrService>(sp => sp.GetRequiredService<HttpOcrService>());
        services.AddSingleton<PdfOcrFallback>();
        services.AddSingleton<IDocumentParser, ImageOcrParser>();

        return services;
    }
}

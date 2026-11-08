using Hemou.Application.Knowledge.Parsing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Knowledge.Parsing;

public static class KnowledgeParsingServiceRegistration
{
    public static IServiceCollection AddHemouKnowledgeParsing(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<ParsingOptions>()
            .Bind(configuration.GetSection(ParsingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IDocumentParser, PdfPigDocumentParser>();
        services.AddSingleton<IDocumentParser, MarkdigDocumentParser>();
        services.AddSingleton<IDocumentParser, PlainTextDocumentParser>();
        services.AddSingleton<IDocumentParserResolver, DocumentParserResolver>();

        return services;
    }
}

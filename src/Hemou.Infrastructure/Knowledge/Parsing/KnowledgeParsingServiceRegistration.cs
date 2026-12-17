using Hemou.Application.Knowledge.Parsing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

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
        services.AddSingleton<IValidateOptions<ParsingOptions>, ParsingOptionsValidator>();

        services.AddOptions<ArchiveOptions>()
            .Bind(configuration.GetSection(ArchiveOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ArchiveOptions>, ArchiveOptionsValidator>();

        services.AddSingleton<IsolatedParseWorkerClient>();
        services.AddSingleton<IChildDocumentExtractor>(sp => sp.GetRequiredService<IsolatedParseWorkerClient>());

        services.AddSingleton<IDocumentParser, PdfPigDocumentParser>();
        services.AddSingleton<IDocumentParser, MarkdigDocumentParser>();
        services.AddSingleton<IDocumentParser, PlainTextDocumentParser>();
        services.AddSingleton<IDocumentParser, WorkerBackedDocumentParser>();
        services.AddSingleton<IDocumentParserResolver, DocumentParserResolver>();

        return services;
    }
}

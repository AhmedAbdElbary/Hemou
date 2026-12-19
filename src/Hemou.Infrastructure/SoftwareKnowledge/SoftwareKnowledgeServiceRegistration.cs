using Hemou.Application.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.Infrastructure.SoftwareKnowledge.Contracts;
using Hemou.Infrastructure.SoftwareKnowledge.Git;
using Hemou.Infrastructure.SoftwareKnowledge.Parsing;
using Hemou.Infrastructure.SoftwareKnowledge.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.SoftwareKnowledge;

public static class SoftwareKnowledgeServiceRegistration
{
    public static IServiceCollection AddHemouSoftwareKnowledge(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<CodeKnowledgeOptions>()
            .Bind(configuration.GetSection(CodeKnowledgeOptions.SectionName))
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<CodeKnowledgeOptions>, CodeKnowledgeOptionsValidator>();
        services.AddSingleton<ICodeRepositoryConfigProvider, ConfiguredCodeRepositoryConfigProvider>();
        services.AddSingleton<GitProcessRunner>();
        services.AddSingleton<IGitSyncService, GitRepositoryConnector>();
        services.AddSingleton<ICodeSnapshotStore, FileSystemCodeSnapshotStore>();
        services.AddSingleton<IAstCodeParser, RoslynCSharpAstParser>();
        services.AddSingleton<IAstCodeParser, TreeSitterAstParser>();
        services.AddSingleton<IAstCodeParserRegistry, DefaultAstCodeParserRegistry>();

        services.AddOptions<ApiContractParsingOptions>()
            .Bind(configuration.GetSection(ApiContractParsingOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ApiContractParsingOptions>, ApiContractParsingOptionsValidator>();
        services.AddSingleton<IApiContractParser, OpenApiContractParser>();
        services.AddSingleton<IApiContractParser, AsyncApiContractParser>();
        services.AddSingleton<IApiContractParser, ProtobufContractParser>();

        services.AddScoped<IRepositoryStore, EfRepositoryStore>();
        services.AddScoped<ICodeUnitRepository, EfCodeUnitRepository>();
        services.AddScoped<ICodeRepositoryReadStore, DapperCodeRepositoryReadStore>();
        services.AddScoped<ICodeSymbolReadStore, DapperCodeSymbolReadStore>();
        services.AddScoped<ICodeSnapshotReadStore, DapperCodeSnapshotReadStore>();
        services.AddScoped<IApiContractReadStore, DapperApiContractReadStore>();
        services.AddScoped<ICodeSnapshotCatalog, DapperCodeSnapshotCatalog>();
        services.AddScoped<IApiContractRepository, EfApiContractRepository>();
        services.AddScoped<IContractSnapshotBundleProvider, DapperContractSnapshotBundleProvider>();

        return services;
    }
}

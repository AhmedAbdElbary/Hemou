using Hemou.Application.Knowledge.Contracts;
using Hemou.Application.Workflow.Contracts;
using Hemou.Infrastructure.Outbox;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Knowledge.Queries;

public static class KnowledgeQueriesServiceRegistration
{
    public static IServiceCollection AddHemouKnowledgeQueries(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<LibraryQueryOptions>()
            .Bind(configuration.GetSection(LibraryQueryOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddScoped<IDocumentAclChecker, KnowledgeDocumentAclChecker>();
        services.AddScoped<IKnowledgeDsrReadStore, PostgresKnowledgeDsrReadStore>();
        services.AddScoped<IOutboxConsumer, KnowledgeDsrDeletionOutboxConsumer>();

        return services;
    }
}

using System.Reflection;
using Hemou.Api;
using Hemou.Api.Configuration;
using Hemou.Api.Middleware;
using Hemou.Application;
using Hemou.Application.Conversation;
using Hemou.Infrastructure.Admin;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Backplane;
using Hemou.Infrastructure.Caching;
using Hemou.Infrastructure.Conversation;
using Hemou.Infrastructure.Deployment;
using Hemou.Infrastructure.Evaluation;
using Hemou.Infrastructure.Health;
using Hemou.Infrastructure.Identity;
using Hemou.Infrastructure.Knowledge.Chunking;
using Hemou.Infrastructure.Knowledge.Classification;
using Hemou.Infrastructure.Knowledge.Extraction;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Hemou.Infrastructure.Knowledge.Intelligence;
using Hemou.Infrastructure.Knowledge.Ocr;
using Hemou.Infrastructure.Knowledge.Parsing;
using Hemou.Infrastructure.Knowledge.Queries;
using Hemou.Infrastructure.Knowledge.Revisions;
using Hemou.Infrastructure.Knowledge.Storage;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Resilience;
using Hemou.Infrastructure.Retrieval;
using Hemou.Infrastructure.Retrieval.Reranking;
using Hemou.Infrastructure.Security;
using Hemou.Infrastructure.SoftwareKnowledge;
using Hemou.Infrastructure.Workflow;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Hemou.Architecture.Tests;

public sealed class RuntimeRoleConventionTests
{
    private static readonly Assembly[] ProductionAssemblies =
    [
        typeof(Hemou.SharedKernel.Result).Assembly,
        typeof(Hemou.Domain.Knowledge.KnowledgeSourceKind).Assembly,
        typeof(Hemou.Application.DependencyInjection).Assembly,
        typeof(AiProviderOptions).Assembly,
        typeof(Program).Assembly
    ];

    [Fact]
    public void EveryBackgroundService_ShouldBeRoleGated_AndRegisteredOnlyForWorkerOrAll()
    {
        var backgroundServiceTypes = ProductionAssemblies
            .SelectMany(a => a.GetTypes())
            .Where(t => !t.IsAbstract && typeof(BackgroundService).IsAssignableFrom(t))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(backgroundServiceTypes);

        var apiHostedTypes = ResolveHostedServiceTypes("Api");
        var workerHostedTypes = ResolveHostedServiceTypes("Worker");
        var allHostedTypes = ResolveHostedServiceTypes("All");

        foreach (var bgType in backgroundServiceTypes)
        {
            Assert.DoesNotContain(bgType, apiHostedTypes);
            Assert.Contains(bgType, workerHostedTypes);
            Assert.Contains(bgType, allHostedTypes);
        }

        Assert.DoesNotContain(typeof(WorkflowStartupRecoveryHostedService), apiHostedTypes);
        Assert.Contains(typeof(WorkflowStartupRecoveryHostedService), workerHostedTypes);
        Assert.Contains(typeof(WorkflowStartupRecoveryHostedService), allHostedTypes);

        Assert.Contains(typeof(RerankerStartupValidator), apiHostedTypes);
        Assert.DoesNotContain(typeof(RerankerStartupValidator), workerHostedTypes);
        Assert.Contains(typeof(RerankerStartupValidator), allHostedTypes);

        Assert.Contains(typeof(PostgresBackplaneListener), apiHostedTypes);
        Assert.DoesNotContain(typeof(PostgresBackplaneListener), workerHostedTypes);
        Assert.Contains(typeof(PostgresBackplaneListener), allHostedTypes);

        Assert.Contains(typeof(ProductionConfigStartupValidator), apiHostedTypes);
        Assert.Contains(typeof(ProductionConfigStartupValidator), workerHostedTypes);
        Assert.Contains(typeof(ToolSchemaStartupValidator), apiHostedTypes);
        Assert.Contains(typeof(ToolSchemaStartupValidator), workerHostedTypes);
    }

    private static HashSet<Type> ResolveHostedServiceTypes(string role)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:Runtime:Role"] = role,
                ["ConnectionStrings:Hemou"] = "Host=127.0.0.1;Port=5432;Database=hemou_arch;Username=hemou;Password=hemou_test_pw",
                ["Hemou:Auth:Authority"] = "https://auth.example.test/realms/hemou",
                ["Hemou:Auth:Audience"] = "hemou-api",
                ["Hemou:Persistence:RunMigrationsOnStartup"] = "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new ArchTestHostEnvironment());
        services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);
        services.AddHemouApplication();
        services.AddHemouAi(configuration);
        services.AddHemouDeployment(configuration);
        services.AddHemouPersistence(configuration);
        services.AddHemouAuditAndOutbox(configuration);
        services.AddHemouObservability(configuration);
        services.AddHemouResilience(configuration);
        services.AddHemouCaching(configuration);
        services.AddHemouGuardrails(configuration);
        services.AddHemouSecurityHardening(configuration);
        services.AddHemouAdmin();
        services.AddHemouEvaluation(configuration);
        services.AddHemouKnowledgeStorage(configuration);
        services.AddHemouKnowledgeFormats(configuration);
        services.AddHemouKnowledgeOcr(configuration);
        services.AddHemouKnowledgeParsing(configuration);
        services.AddHemouKnowledgeIntelligence(configuration);
        services.AddHemouKnowledgeClassification(configuration);
        services.AddHemouKnowledgeExtraction(configuration);
        services.AddHemouKnowledgeRevisions(configuration);
        services.AddHemouKnowledgeChunking(configuration);
        services.AddHemouKnowledgeIngestion(configuration);
        services.AddHemouKnowledgeQueries(configuration);
        services.AddHemouRetrieval(configuration);
        services.AddHemouSoftwareKnowledge(configuration);
        services.AddHemouConversation();
        services.AddHemouHealth(configuration);
        services.AddHemouIdentity(configuration);
        services.AddHemouWorkflow(configuration);

        services.AddOptions<ChatSettings>()
            .Bind(configuration.GetSection(ChatSettings.SectionName));
        services.AddSingleton<IConversationRagSettingsProvider, ConfiguredConversationRagSettingsProvider>();

        using var provider = services.BuildServiceProvider();
        return provider.GetServices<IHostedService>()
            .Select(s => s.GetType())
            .ToHashSet();
    }

    private sealed class ArchTestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "Hemou.Architecture.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

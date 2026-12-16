using Hemou.Application.Audit;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Audit;
using Hemou.Infrastructure.Backplane;
using Hemou.Infrastructure.Deployment;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Audit;

public static class AuditServiceRegistration
{
    public static IServiceCollection AddHemouAuditAndOutbox(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var runtime = RuntimeOptions.ResolveOrGetRegistered(services, configuration);

        services.AddOptions<AuditOptions>()
            .Bind(configuration.GetSection(AuditOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<OutboxOptions>()
            .Bind(configuration.GetSection(OutboxOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IPiiRedactor, RegexAndFieldPiiRedactor>();
        services.AddScoped<IAuditEntryRepository, PostgresAuditEntryRepository>();
        services.AddScoped<IAuditReadStore, AuditReadStore>();
        services.AddScoped<IAuditDsrReadStore, PostgresAuditDsrReadStore>();

        services.AddScoped<IIntegrationEventOutbox, ScopedIntegrationEventOutbox>();
        services.AddScoped<IOutboxConsumer, AuditDsrDeletionOutboxConsumer>();
        services.AddScoped<IOutboxConsumer, AuditOutboxConsumer>();

        services.AddScoped<EfCoreUnitOfWork>();
        services.AddScoped<IUnitOfWork>(sp => new OutboxUnitOfWorkDecorator(
            sp.GetRequiredService<EfCoreUnitOfWork>(),
            sp.GetRequiredService<IIntegrationEventOutbox>(),
            sp.GetRequiredService<IDbSession>(),
            sp.GetService<IRetrievalCache>(),
            sp.GetService<IRetrievalCacheMutationTracker>(),
            sp.GetService<IRetrievalCacheEpochStore>()));

        if (runtime.RunsWorker)
        {
            services.AddSingleton<OutboxDispatcherService>();
            services.AddHostedService(sp => sp.GetRequiredService<OutboxDispatcherService>());

            services.AddSingleton<AuditRetentionWorker>();
            services.AddHostedService(sp => sp.GetRequiredService<AuditRetentionWorker>());
        }

        return services;
    }
}

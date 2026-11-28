using Hemou.Application.Common;
using Hemou.Application.Common.Behaviors;
using Hemou.Application.Conversation;
using Hemou.Application.Knowledge;
using Hemou.Application.Retrieval;
using Hemou.Application.Retrieval.Contracts;
using Mediator;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddHemouApplication(this IServiceCollection services)
    {
        services.AddScoped<IDomainEventDispatcher, InProcessDomainEventDispatcher>();
        services.AddScoped<DocumentChunkIndexingService>();
        services.AddScoped<IngestDocumentService>();
        services.AddSingleton<IQueryRouter, DocsOnlyQueryRouter>();
        services.AddSingleton<RrfFusionRanker>();
        services.AddSingleton<IStructuredQuestionDetector, StructuredQuestionDetector>();
        services.AddSingleton<IConversationTokenEstimator, CharsPerTokenEstimator>();
        services.AddSingleton<PromptTokenBudgetAllocator>();
        services.AddSingleton<RagPromptBuilder>();
        services.AddSingleton<AbstentionPolicy>();
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(ObservabilityPipelineBehavior<,>));
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(LoggingBehavior<,>));
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
        services.AddScoped(typeof(IPipelineBehavior<,>), typeof(UnitOfWorkBehavior<,>));

        return services;
    }
}

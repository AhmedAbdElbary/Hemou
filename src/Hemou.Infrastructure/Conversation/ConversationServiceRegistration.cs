using Hemou.Application.Conversation;
using Hemou.Application.Conversation.Contracts;
using Hemou.Domain.Conversation;
using Hemou.Infrastructure.Conversation.Persistence;
using Hemou.Infrastructure.Outbox;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Conversation;

public static class ConversationServiceRegistration
{
    public static IServiceCollection AddHemouConversation(this IServiceCollection services)
    {
        services.AddScoped<IConversationRepository, EfConversationRepository>();
        services.AddScoped<IConversationReadStore, DapperConversationReadStore>();
        services.AddScoped<IConversationDsrReadStore, PostgresConversationDsrReadStore>();
        services.AddScoped<IOutboxConsumer, ConversationDsrDeletionOutboxConsumer>();

        return services;
    }
}

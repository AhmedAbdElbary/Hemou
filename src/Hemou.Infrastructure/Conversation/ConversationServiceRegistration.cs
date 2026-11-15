using Hemou.Application.Conversation;
using Hemou.Domain.Conversation;
using Hemou.Infrastructure.Conversation.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Conversation;

public static class ConversationServiceRegistration
{
    public static IServiceCollection AddHemouConversation(this IServiceCollection services)
    {
        services.AddScoped<IConversationRepository, EfConversationRepository>();
        services.AddScoped<IConversationReadStore, DapperConversationReadStore>();

        return services;
    }
}

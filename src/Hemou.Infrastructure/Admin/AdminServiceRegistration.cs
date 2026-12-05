using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Admin;

public static class AdminServiceRegistration
{
    public static IServiceCollection AddHemouAdmin(this IServiceCollection services)
    {
        services.AddScoped<AdminConfigurationStore>();
        return services;
    }
}

using Hemou.Application.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Admin;

public static class AdminServiceRegistration
{
    public static IServiceCollection AddHemouAdmin(this IServiceCollection services)
    {
        services.AddScoped<IAdminConfigurationReadStore, AdminConfigurationReadStore>();
        services.AddScoped<IAccessReviewReadStore, AccessReviewReadStore>();
        services.AddScoped<IAdminConfigurationRepository, AdminConfigurationRepository>();
        services.AddSingleton<IAdminParserCatalog, AdminParserCatalog>();
        services.AddSingleton<IAdminConfigurationSnapshotProvider, AdminConfigurationSnapshotProvider>();
        return services;
    }
}

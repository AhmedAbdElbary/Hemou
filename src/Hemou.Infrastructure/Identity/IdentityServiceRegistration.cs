using Hemou.Application.Identity.Contracts;
using Hemou.Application.Identity.Privacy;
using Hemou.Domain.Identity;
using Hemou.Infrastructure.Deployment;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Hemou.Infrastructure.Identity;

public static class IdentityServiceRegistration
{
    public static IServiceCollection AddHemouIdentity(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var runtime = RuntimeOptions.ResolveOrGetRegistered(services, configuration);

        services.AddOptions<AuthOptions>()
            .Bind(configuration.GetSection(AuthOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IValidateOptions<AuthOptions>, AuthOptionsValidator>();

        services.AddOptions<ComplianceOptions>()
            .Bind(configuration.GetSection(ComplianceOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IComplianceSettingsProvider, OptionsComplianceSettingsProvider>();

        services.AddOptions<PrivacyOptions>()
            .Bind(configuration.GetSection(PrivacyOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<IPrivacySettingsProvider, OptionsPrivacySettingsProvider>();
        services.AddScoped<IDataSubjectRequestRepository, PostgresDataSubjectRequestRepository>();
        services.AddScoped<IDataSubjectRequestReadStore, PostgresDataSubjectRequestReadStore>();
        services.AddScoped<IDataSubjectDeletionStepTracker, PostgresDataSubjectDeletionStepTracker>();

        if (runtime.RunsWorker)
        {
            services.AddSingleton<DsrRetentionWorker>();
            services.AddHostedService(sp => sp.GetRequiredService<DsrRetentionWorker>());
        }

        var authOptions = configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions();

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUserAccessor, HttpContextCurrentUserAccessor>();
        services.AddScoped<IUserTokenAccessor, HttpContextUserTokenAccessor>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.RequireHttpsMetadata = authOptions.RequireHttpsMetadata;
                if (!string.IsNullOrWhiteSpace(authOptions.Authority))
                    options.Authority = authOptions.Authority;

                var validIssuers = authOptions.ValidIssuers
                    .Where(i => !string.IsNullOrWhiteSpace(i))
                    .Select(i => i.Trim())
                    .ToArray();

                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuers = validIssuers.Length > 0 ? validIssuers : null,
                    ValidIssuer = validIssuers.Length == 0 && !string.IsNullOrWhiteSpace(authOptions.Authority)
                        ? authOptions.Authority
                        : null,
                    ValidateAudience = true,
                    ValidAudience = authOptions.Audience,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ClockSkew = TimeSpan.FromSeconds(authOptions.ClockSkewSeconds),
                    NameClaimType = "sub",
                    RoleClaimType = authOptions.RoleClaimType
                };

                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = ctx =>
                        KeycloakJwtClaimsHelper.MapRealmRolesOnTokenValidated(ctx, authOptions.RoleClaimType)
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(HemouAuthorizationPolicies.RequireReader, policy =>
                policy.RequireRole(
                    nameof(HemouRole.Reader),
                    nameof(HemouRole.Engineer),
                    nameof(HemouRole.DocumentController),
                    nameof(HemouRole.Approver),
                    nameof(HemouRole.Admin)))
            .AddPolicy(HemouAuthorizationPolicies.RequireEngineer, policy =>
                policy.RequireRole(
                    nameof(HemouRole.Engineer),
                    nameof(HemouRole.Admin)))
            .AddPolicy(HemouAuthorizationPolicies.RequireDocumentController, policy =>
                policy.RequireRole(
                    nameof(HemouRole.DocumentController),
                    nameof(HemouRole.Admin)))
            .AddPolicy(HemouAuthorizationPolicies.RequireApprover, policy =>
                policy.RequireRole(
                    nameof(HemouRole.Approver),
                    nameof(HemouRole.Admin)))
            .AddPolicy(HemouAuthorizationPolicies.RequireAdmin, policy =>
                policy.RequireRole(nameof(HemouRole.Admin)));

        return services;
    }
}

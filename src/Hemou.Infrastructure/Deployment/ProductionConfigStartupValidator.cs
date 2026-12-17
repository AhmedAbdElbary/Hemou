using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Hemou.Infrastructure.Deployment;

public sealed class ProductionConfigStartupValidator(
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<ProductionConfigStartupValidator> logger) : IHostedService
{
    private static readonly string[] KnownWeakSecrets =
    [
        "change_me",
        "postgres",
        "password",
        "admin",
        "HemouDemoAdmin!2026"
    ];

    private static readonly string[] SecretConfigKeys =
    [
        "Hemou:Ai:ApiKey",
        "Hemou:BlobStore:S3:AccessKey",
        "Hemou:BlobStore:S3:SecretKey",
        "Hemou:Tools:TokenExchange:ClientSecret"
    ];

    public Task StartAsync(CancellationToken cancellationToken)
    {
        EnsureValid(configuration, environment, logger);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public static void EnsureValid(
        IConfiguration configuration,
        IHostEnvironment environment,
        ILogger? logger = null)
    {
        var result = Validate(configuration, environment);
        if (!result.IsValid)
        {
            logger?.LogCritical(
                "Production configuration validation failed with {ViolationCount} violation(s): {Violations}",
                result.Violations.Count,
                string.Join("; ", result.Violations));

            throw new InvalidOperationException(
                $"Production configuration validation failed: {string.Join("; ", result.Violations)}");
        }

        if (!environment.IsDevelopment() &&
            configuration.GetValue<bool>("Hemou:Deployment:AllowInsecureOidcMetadataInLocalMode") &&
            configuration.GetValue<bool?>("Hemou:Auth:RequireHttpsMetadata") == false)
        {
            logger?.LogWarning(
                "Hemou:Deployment:AllowInsecureOidcMetadataInLocalMode is enabled; OIDC metadata is fetched over HTTP. Local Compose only.");
        }

        if (!environment.IsDevelopment() &&
            !string.IsNullOrWhiteSpace(configuration["Hemou:Ai:ApiKey"]))
        {
            logger?.LogWarning(
                "Legacy configuration 'Hemou:Ai:ApiKey' is set outside Development. Prefer secret references (env:/file:) via admin_ai_providers.");
        }
    }

    public static ProductionConfigValidationResult Validate(
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        if (environment.IsDevelopment())
            return new ProductionConfigValidationResult([]);

        var violations = new List<string>();
        var modeText = configuration["Hemou:Deployment:Mode"];
        var hasMode = Enum.TryParse<DeploymentMode>(modeText, ignoreCase: true, out var mode);
        var isProductionMode = hasMode && mode == DeploymentMode.Production;
        var allowsInsecureLocalMetadata = hasMode && mode == DeploymentMode.Local &&
            configuration.GetValue<bool>("Hemou:Deployment:AllowInsecureOidcMetadataInLocalMode");

        // Explicit double opt-in for the local Compose overlay, whose in-network Keycloak speaks plain HTTP.
        var requireHttpsMetadata = configuration.GetValue<bool?>("Hemou:Auth:RequireHttpsMetadata") ?? true;
        if (!requireHttpsMetadata && !allowsInsecureLocalMetadata)
        {
            violations.Add("Hemou:Auth:RequireHttpsMetadata must be true outside Development.");
        }

        if (isProductionMode)
        {
            var authority = configuration["Hemou:Auth:Authority"];
            if (!string.IsNullOrWhiteSpace(authority) && !IsHttpsUri(authority))
            {
                violations.Add("Hemou:Auth:Authority must use https:// when Hemou:Deployment:Mode is Production.");
            }

            var publicAuthority = configuration["Hemou:Auth:PublicAuthority"];
            if (!string.IsNullOrWhiteSpace(publicAuthority) && !IsHttpsUri(publicAuthority))
            {
                violations.Add("Hemou:Auth:PublicAuthority must use https:// when Hemou:Deployment:Mode is Production.");
            }

            var enableHsts = configuration.GetValue<bool?>("Hemou:Security:EnableHsts") ?? true;
            if (!enableHsts)
            {
                violations.Add("Hemou:Security:EnableHsts must be true when Hemou:Deployment:Mode is Production.");
            }
        }

        ValidateDashboardGates(configuration, violations);
        ValidateCors(configuration, isProductionMode, violations);
        ValidateDatabaseAndSecrets(configuration, isProductionMode, violations);

        // The demo-only Local Compose mode migrates its throwaway database on start; every other mode must back up first.
        var isLocalMode = hasMode && mode == DeploymentMode.Local;
        if (!isLocalMode &&
            configuration.GetValue<bool>("Hemou:Persistence:RunMigrationsOnStartup") &&
            !configuration.GetValue<bool>("Hemou:Database:PreMigrationBackupRequired"))
        {
            violations.Add(
                "Hemou:Persistence:RunMigrationsOnStartup requires Hemou:Database:PreMigrationBackupRequired=true outside Development and Local mode.");
        }

        return new ProductionConfigValidationResult(violations);
    }

    private static void ValidateDashboardGates(IConfiguration configuration, List<string> violations)
    {
        if (string.Equals(configuration["DOTNET_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS"], "true", StringComparison.OrdinalIgnoreCase))
        {
            violations.Add("DOTNET_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS must not be enabled outside Development.");
        }

        if (string.Equals(configuration["ASPIRE_ALLOW_UNSECURED_TRANSPORT"], "true", StringComparison.OrdinalIgnoreCase))
        {
            violations.Add("ASPIRE_ALLOW_UNSECURED_TRANSPORT must not be enabled outside Development.");
        }
    }

    private static void ValidateCors(
        IConfiguration configuration,
        bool isProductionMode,
        List<string> violations)
    {
        var origins = configuration.GetSection("Hemou:Cors:AllowedOrigins").Get<string[]>() ?? [];

        if (origins.Any(o => o.Contains('*', StringComparison.Ordinal)))
        {
            violations.Add("Hemou:Cors:AllowedOrigins must not contain wildcard '*' outside Development.");
        }

        if (!isProductionMode)
            return;

        if (origins.Length == 0)
        {
            violations.Add("Hemou:Cors:AllowedOrigins must not be empty when Hemou:Deployment:Mode is Production.");
            return;
        }

        if (origins.Any(o => !IsHttpsUri(o)))
        {
            violations.Add("Hemou:Cors:AllowedOrigins must only contain https:// origins when Hemou:Deployment:Mode is Production.");
        }
    }

    private static void ValidateDatabaseAndSecrets(
        IConfiguration configuration,
        bool isProductionMode,
        List<string> violations)
    {
        var requireDbTls = configuration.GetValue<bool>("Hemou:Database:RequireTls") || isProductionMode;
        var connStr = configuration["ConnectionStrings:Hemou"];

        if (!string.IsNullOrWhiteSpace(connStr))
        {
            NpgsqlConnectionStringBuilder csb;
            try
            {
                csb = new NpgsqlConnectionStringBuilder(connStr);
            }
            catch (ArgumentException)
            {
                violations.Add("ConnectionStrings:Hemou is not a valid PostgreSQL connection string.");
                csb = null!;
            }

            if (csb is not null)
            {
                if (requireDbTls && csb.SslMode is not (SslMode.Require or SslMode.VerifyCA or SslMode.VerifyFull))
                {
                    violations.Add("ConnectionStrings:Hemou must set SSL Mode to Require, VerifyCA, or VerifyFull.");
                }

                if (string.IsNullOrWhiteSpace(csb.Password) || IsWeakSecret(csb.Password))
                {
                    violations.Add("ConnectionStrings:Hemou password is missing or uses a known default/weak secret.");
                }
            }
        }
        else if (requireDbTls)
        {
            violations.Add("ConnectionStrings:Hemou must be configured with TLS when RequireTls or Production mode is enabled.");
        }

        foreach (var key in SecretConfigKeys)
        {
            var value = configuration[key];
            if (!string.IsNullOrWhiteSpace(value) && IsWeakSecret(value))
            {
                violations.Add($"Configured secret '{key}' uses a known default/weak value.");
            }
        }
    }

    private static bool IsHttpsUri(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

    private static bool IsWeakSecret(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0)
            return true;

        foreach (var weak in KnownWeakSecrets)
        {
            if (string.Equals(trimmed, weak, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }
}

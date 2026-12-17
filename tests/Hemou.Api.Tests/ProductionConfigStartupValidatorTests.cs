using Hemou.Api.Tests.Fakes;
using Hemou.Infrastructure.Deployment;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Hemou.Api.Tests;

public sealed class ProductionConfigStartupValidatorTests
{
    [Fact]
    public void Validate_DevelopmentEnvironment_PassesWithDevSettings()
    {
        var config = BuildConfig(new Dictionary<string, string?>
        {
            ["Hemou:Deployment:Mode"] = "Production",
            ["Hemou:Auth:RequireHttpsMetadata"] = "false",
            ["Hemou:Auth:Authority"] = "http://localhost:8180/realms/hemou",
            ["Hemou:Cors:AllowedOrigins:0"] = "*",
            ["Hemou:Security:EnableHsts"] = "false",
            ["DOTNET_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS"] = "true",
            ["ConnectionStrings:Hemou"] = "Host=localhost;Database=hemou;Username=postgres;Password=change_me;SSL Mode=Disable"
        });

        var result = ProductionConfigStartupValidator.Validate(config, new FakeHostEnvironment(Environments.Development));

        Assert.True(result.IsValid);
        Assert.Empty(result.Violations);
    }

    [Fact]
    public void Validate_ValidProductionConfig_Passes()
    {
        var config = BuildConfig(ValidProductionSettings());

        var result = ProductionConfigStartupValidator.Validate(config, new FakeHostEnvironment(Environments.Production));

        Assert.True(result.IsValid);
        Assert.Empty(result.Violations);
    }

    [Fact]
    public void Validate_Production_RejectsRequireHttpsMetadataFalse()
    {
        var settings = ValidProductionSettings();
        settings["Hemou:Auth:RequireHttpsMetadata"] = "false";

        var result = ProductionConfigStartupValidator.Validate(BuildConfig(settings), new FakeHostEnvironment(Environments.Production));

        Assert.False(result.IsValid);
        Assert.Contains(result.Violations, v => v.Contains("RequireHttpsMetadata", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_LocalModeWithExplicitOptIn_AllowsRequireHttpsMetadataFalse()
    {
        var settings = ValidProductionSettings();
        settings["Hemou:Deployment:Mode"] = "Local";
        settings["Hemou:Deployment:AllowInsecureOidcMetadataInLocalMode"] = "true";
        settings["Hemou:Auth:RequireHttpsMetadata"] = "false";

        var result = ProductionConfigStartupValidator.Validate(BuildConfig(settings), new FakeHostEnvironment(Environments.Production));

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("Local", null)]
    [InlineData("Production", "true")]
    public void Validate_WithoutLocalModeAndOptIn_RejectsRequireHttpsMetadataFalse(string mode, string? optIn)
    {
        var settings = ValidProductionSettings();
        settings["Hemou:Deployment:Mode"] = mode;
        settings["Hemou:Deployment:AllowInsecureOidcMetadataInLocalMode"] = optIn;
        settings["Hemou:Auth:RequireHttpsMetadata"] = "false";

        var result = ProductionConfigStartupValidator.Validate(BuildConfig(settings), new FakeHostEnvironment(Environments.Production));

        Assert.Contains(result.Violations, v => v.Contains("RequireHttpsMetadata", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_ProductionMode_RejectsMigrationsOnStartupWithoutBackupGate()
    {
        var settings = ValidProductionSettings();
        settings["Hemou:Persistence:RunMigrationsOnStartup"] = "true";
        settings["Hemou:Database:PreMigrationBackupRequired"] = "false";

        var rejected = ProductionConfigStartupValidator.Validate(BuildConfig(settings), new FakeHostEnvironment(Environments.Production));
        settings["Hemou:Database:PreMigrationBackupRequired"] = "true";
        var accepted = ProductionConfigStartupValidator.Validate(BuildConfig(settings), new FakeHostEnvironment(Environments.Production));

        Assert.Contains(rejected.Violations, v => v.Contains("PreMigrationBackupRequired", StringComparison.Ordinal));
        Assert.True(accepted.IsValid, string.Join("; ", accepted.Violations));
    }

    [Fact]
    public void Validate_ProductionMode_RejectsNonHttpsAuthority()
    {
        var settings = ValidProductionSettings();
        settings["Hemou:Auth:Authority"] = "http://auth.example.com/realms/hemou";

        var result = ProductionConfigStartupValidator.Validate(BuildConfig(settings), new FakeHostEnvironment(Environments.Production));

        Assert.False(result.IsValid);
        Assert.Contains(result.Violations, v => v.Contains("Authority", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_ProductionMode_RejectsNonHttpsPublicAuthority_AndAcceptsHttpsPublicAuthority()
    {
        var invalidSettings = ValidProductionSettings();
        invalidSettings["Hemou:Auth:PublicAuthority"] = "http://localhost:8180/realms/hemou";

        var rejected = ProductionConfigStartupValidator.Validate(
            BuildConfig(invalidSettings),
            new FakeHostEnvironment(Environments.Production));

        Assert.False(rejected.IsValid);
        Assert.Contains(rejected.Violations, v => v.Contains("PublicAuthority", StringComparison.Ordinal));

        var validSettings = ValidProductionSettings();
        validSettings["Hemou:Auth:PublicAuthority"] = "https://login.example.com/realms/hemou";

        var accepted = ProductionConfigStartupValidator.Validate(
            BuildConfig(validSettings),
            new FakeHostEnvironment(Environments.Production));

        Assert.True(accepted.IsValid, string.Join("; ", accepted.Violations));
    }

    [Fact]
    public void Validate_ProductionMode_RejectsWildcardCors()
    {
        var settings = ValidProductionSettings();
        settings["Hemou:Cors:AllowedOrigins:0"] = "*";

        var result = ProductionConfigStartupValidator.Validate(BuildConfig(settings), new FakeHostEnvironment(Environments.Production));

        Assert.False(result.IsValid);
        Assert.Contains(result.Violations, v => v.Contains("AllowedOrigins", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Host=db.example.com;Database=hemou;Username=hemou_app;Password=strong_pw_123")]
    [InlineData("Host=db.example.com;Database=hemou;Username=hemou_app;Password=strong_pw_123;SSL Mode=Disable")]
    [InlineData("Host=db.example.com;Database=hemou;Username=hemou_app;Password=strong_pw_123;SSL Mode=Prefer")]
    public void Validate_RequireTls_RejectsMissingOrWeakSslMode(string connectionString)
    {
        var settings = ValidProductionSettings();
        settings["ConnectionStrings:Hemou"] = connectionString;

        var result = ProductionConfigStartupValidator.Validate(BuildConfig(settings), new FakeHostEnvironment(Environments.Production));

        Assert.False(result.IsValid);
        Assert.Contains(result.Violations, v => v.Contains("SSL Mode", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("change_me")]
    [InlineData("postgres")]
    [InlineData("HemouDemoAdmin!2026")]
    public void Validate_DefaultOrWeakPassword_RejectsWithoutLeakingSecretValue(string secret)
    {
        var settings = ValidProductionSettings();
        settings["ConnectionStrings:Hemou"] =
            $"Host=db.example.com;Database=hemou;Username=hemou_app;Password={secret};SSL Mode=VerifyFull";

        var result = ProductionConfigStartupValidator.Validate(BuildConfig(settings), new FakeHostEnvironment(Environments.Production));

        Assert.False(result.IsValid);
        Assert.Contains(result.Violations, v => v.Contains("ConnectionStrings:Hemou", StringComparison.Ordinal));
        Assert.All(result.Violations, v => Assert.DoesNotContain(secret, v, StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_ProductionMode_RejectsHstsDisabled()
    {
        var settings = ValidProductionSettings();
        settings["Hemou:Security:EnableHsts"] = "false";

        var result = ProductionConfigStartupValidator.Validate(BuildConfig(settings), new FakeHostEnvironment(Environments.Production));

        Assert.False(result.IsValid);
        Assert.Contains(result.Violations, v => v.Contains("EnableHsts", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_NonDevelopment_RejectsAnonymousDashboardFlag()
    {
        var settings = ValidProductionSettings();
        settings["DOTNET_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS"] = "true";

        var result = ProductionConfigStartupValidator.Validate(BuildConfig(settings), new FakeHostEnvironment(Environments.Production));

        Assert.False(result.IsValid);
        Assert.Contains(result.Violations, v => v.Contains("DOTNET_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS", StringComparison.Ordinal));
    }

    [Fact]
    public void Startup_ProductionEnvironmentWithDevGateEnabled_FailsFast()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("ConnectionStrings:Hemou", "Host=127.0.0.1;Port=5432;Database=hemou_test;Username=hemou;Password=strong_test_pw_99");
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "false");
            builder.UseSetting("Hemou:Ingestion:EnableWorker", "false");
            builder.UseSetting("Hemou:Auth:Authority", string.Empty);
            builder.UseSetting("Hemou:Auth:Audience", TestJwtTokenIssuer.Audience);
            builder.UseSetting("Hemou:Auth:ValidIssuers:0", TestJwtTokenIssuer.Issuer);
            builder.UseSetting("Hemou:Auth:RequireHttpsMetadata", "false");
        });

        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("RequireHttpsMetadata", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Startup_ProductionWithDevGateAndRunMigrationsOnStartup_FailsBeforeConnectingToDatabase()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("ConnectionStrings:Hemou", "Host=127.0.0.1;Port=1;Database=hemou_unreachable;Username=hemou;Password=strong_test_pw_99");
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            builder.UseSetting("Hemou:Ingestion:EnableWorker", "false");
            builder.UseSetting("Hemou:Auth:Authority", string.Empty);
            builder.UseSetting("Hemou:Auth:Audience", TestJwtTokenIssuer.Audience);
            builder.UseSetting("Hemou:Auth:ValidIssuers:0", TestJwtTokenIssuer.Issuer);
            builder.UseSetting("Hemou:Auth:RequireHttpsMetadata", "false");
        });

        // Must fail with InvalidOperationException from ProductionConfigStartupValidator before DbMigrationRunner attempts to connect to Port=1.
        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("RequireHttpsMetadata", ex.Message, StringComparison.Ordinal);
    }

    private static Dictionary<string, string?> ValidProductionSettings() => new()
    {
        ["Hemou:Deployment:Mode"] = "Production",
        ["Hemou:Auth:RequireHttpsMetadata"] = "true",
        ["Hemou:Auth:Authority"] = "https://auth.example.com/realms/hemou",
        ["Hemou:Cors:AllowedOrigins:0"] = "https://hemou.example.com",
        ["Hemou:Security:EnableHsts"] = "true",
        ["Hemou:Database:RequireTls"] = "true",
        ["ConnectionStrings:Hemou"] = "Host=db.example.com;Database=hemou;Username=hemou_app;Password=StrongProdSecret!987;SSL Mode=VerifyFull"
    };

    private static IConfiguration BuildConfig(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Hemou.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

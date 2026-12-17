using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Admin;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.Workflow;
using Hemou.Domain.Workflow;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Backplane;
using Hemou.Infrastructure.Caching;
using Hemou.Infrastructure.Deployment;
using Hemou.Infrastructure.Health;
using Hemou.Infrastructure.Identity;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Hemou.Infrastructure.Knowledge.Storage;
using Hemou.Infrastructure.Observability;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Retrieval.Reranking;
using Hemou.Infrastructure.Workflow;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Hemou.Api.Tests;

public sealed class RuntimeRoleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-role-tests-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public void RoleApi_RegistersNoF7BackgroundServices_AndKeepsCoreValidators()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Runtime:Role", "Api");
            b.UseSetting("Hemou:BlobStore:AllowSharedLocalVolumeInSplitRole", "true");
        });

        var hostedTypes = factory.Services.GetServices<IHostedService>()
            .Select(s => s.GetType())
            .ToHashSet();

        Assert.DoesNotContain(typeof(OutboxDispatcherService), hostedTypes);
        Assert.DoesNotContain(typeof(AuditRetentionWorker), hostedTypes);
        Assert.DoesNotContain(typeof(IngestionWorker), hostedTypes);
        Assert.DoesNotContain(typeof(ApprovalExpirySweepService), hostedTypes);
        Assert.DoesNotContain(typeof(WorkflowStartupRecoveryHostedService), hostedTypes);
        Assert.DoesNotContain(typeof(DsrRetentionWorker), hostedTypes);
        Assert.DoesNotContain(typeof(OpsMetrics), hostedTypes);

        Assert.Contains(typeof(ProductionConfigStartupValidator), hostedTypes);
        Assert.Contains(typeof(ToolSchemaStartupValidator), hostedTypes);
        Assert.Contains(typeof(RerankerStartupValidator), hostedTypes);
        Assert.Contains(typeof(PostgresBackplaneListener), hostedTypes);
    }

    [Fact]
    public async Task RoleWorker_MapsNoBusinessApiEndpoints_WhileHealthRemainsMapped()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Runtime:Role", "Worker");
            b.UseSetting("Hemou:BlobStore:AllowSharedLocalVolumeInSplitRole", "true");
        });

        using var client = factory.CreateClient();
        using var authedClient = factory.CreateClient();
        authedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestJwtTokenIssuer.IssueToken("admin-user", ["Admin"]));

        using var healthResp = await client.GetAsync("/api/health");
        Assert.NotEqual(HttpStatusCode.NotFound, healthResp.StatusCode);

        string[] businessGetRoutes =
        [
            "/api/me",
            "/api/ingestion/jobs",
            "/api/knowledge/documents",
            "/api/code/repositories",
            "/api/contracts",
            "/api/graph",
            "/api/review/items",
            "/api/chat/conversations",
            "/api/approvals",
            "/api/audit/events",
            "/api/evaluation/runs",
            "/api/admin/sources",
            "/api/privacy/dsr"
        ];

        foreach (var route in businessGetRoutes)
        {
            using var resp = await authedClient.GetAsync(route);
            Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
        }
    }

    [Fact]
    public async Task RoleWorker_WithRerankerEnabledAndMissingModel_StartsSuccessfully_WhileRoleApiFailsFast()
    {
        var missingModelPath = Path.Combine(_tempRoot, "missing-reranker-model");

        using (var workerBase = new HemouApiFactory())
        using (var workerFactory = workerBase.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Runtime:Role", "Worker");
            b.UseSetting("Hemou:BlobStore:AllowSharedLocalVolumeInSplitRole", "true");
            b.UseSetting("Hemou:Retrieval:Reranker:Enabled", "true");
            b.UseSetting("Hemou:Retrieval:Reranker:ModelPath", missingModelPath);
        }))
        {
            using var client = workerFactory.CreateClient();
            using var healthResp = await client.GetAsync("/api/health");
            Assert.NotEqual(HttpStatusCode.NotFound, healthResp.StatusCode);
        }

        using var apiBase = new HemouApiFactory();
        using var apiFactory = apiBase.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Runtime:Role", "Api");
            b.UseSetting("Hemou:BlobStore:AllowSharedLocalVolumeInSplitRole", "true");
            b.UseSetting("Hemou:Retrieval:Reranker:Enabled", "true");
            b.UseSetting("Hemou:Retrieval:Reranker:ModelPath", missingModelPath);
        });

        Assert.Throws<DirectoryNotFoundException>(() => apiFactory.CreateClient());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyOrWhitespaceRuntimeRole_DefaultsToAll_WithoutThrowingOnStartup(string rawRole)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:Runtime:Role"] = rawRole
            })
            .Build();

        Assert.Equal(RuntimeRole.All, RuntimeOptions.ResolveRole(config));

        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
            b.UseSetting("Hemou:Runtime:Role", rawRole));

        using var client = factory.CreateClient();
        var options = factory.Services.GetRequiredService<IOptions<RuntimeOptions>>().Value;
        Assert.Equal(RuntimeRole.All, options.Role);
    }

    [Theory]
    [InlineData("InvalidRole")]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("All, Worker")]
    [InlineData("Api,Worker")]
    public void InvalidRuntimeRole_FailsFast_InResolverAndValidator(string invalidRole)
    {
        var invalidConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:Runtime:Role"] = invalidRole
            })
            .Build();

        Assert.Throws<InvalidOperationException>(() => RuntimeOptions.ResolveRole(invalidConfig));

        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
            b.UseSetting("Hemou:Runtime:Role", invalidRole));

        Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        var validator = new RuntimeOptionsValidator();
        var result = validator.Validate(null, new RuntimeOptions { Role = (RuntimeRole)99 });
        Assert.True(result.Failed);
    }

    [Fact]
    public void RuntimeRole_CapturedOnceAtRegistration_IgnoresLaterConfigurationMutation()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:Runtime:Role"] = "Api"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHemouDeployment(config);

        config["Hemou:Runtime:Role"] = "Worker";

        services.AddHemouHealth(config);

        using var provider = services.BuildServiceProvider();
        var resolvedOptions = provider.GetRequiredService<IOptions<RuntimeOptions>>().Value;
        Assert.Equal(RuntimeRole.Api, resolvedOptions.Role);
        Assert.False(resolvedOptions.RunsWorker);
    }

    [Fact]
    public void ObservabilityServiceName_DefaultsByRole_UnlessExplicitlyConfigured()
    {
        using (var workerBase = new HemouApiFactory())
        using (var workerFactory = workerBase.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Runtime:Role", "Worker");
            b.UseSetting("Hemou:BlobStore:AllowSharedLocalVolumeInSplitRole", "true");
        }))
        {
            var opts = workerFactory.Services.GetRequiredService<IOptions<ObservabilityOptions>>().Value;
            Assert.Equal("hemou-worker", opts.ServiceName);
        }

        using (var apiBase = new HemouApiFactory())
        using (var apiFactory = apiBase.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Runtime:Role", "Api");
            b.UseSetting("Hemou:BlobStore:AllowSharedLocalVolumeInSplitRole", "true");
        }))
        {
            var opts = apiFactory.Services.GetRequiredService<IOptions<ObservabilityOptions>>().Value;
            Assert.Equal("hemou-api", opts.ServiceName);
        }

        using (var customBase = new HemouApiFactory())
        using (var customFactory = customBase.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Runtime:Role", "Worker");
            b.UseSetting("Hemou:BlobStore:AllowSharedLocalVolumeInSplitRole", "true");
            b.UseSetting("Hemou:Observability:ServiceName", "custom-worker-svc");
        }))
        {
            var opts = customFactory.Services.GetRequiredService<IOptions<ObservabilityOptions>>().Value;
            Assert.Equal("custom-worker-svc", opts.ServiceName);
        }
    }

    [Theory]
    [InlineData("Api")]
    [InlineData("Worker")]
    public void SplitRole_WithRetrievalCacheEnabled_FailsFastOnStartup(string role)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Runtime:Role", role);
            b.UseSetting("Hemou:BlobStore:AllowSharedLocalVolumeInSplitRole", "true");
            b.UseSetting("Hemou:Caching:RetrievalCacheEnabled", "true");
        });

        var ex = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
        Assert.Contains("Hemou:Caching:RetrievalCacheEnabled", ex.Message, StringComparison.Ordinal);
        Assert.Contains("A2", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RoleAll_WithRetrievalCacheEnabled_StartsCleanly()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Runtime:Role", "All");
            b.UseSetting("Hemou:Caching:RetrievalCacheEnabled", "true");
        });

        using var client = factory.CreateClient();
        var cachingOptions = factory.Services.GetRequiredService<IOptions<CachingOptions>>().Value;
        Assert.True(cachingOptions.RetrievalCacheEnabled);
        Assert.NotNull(factory.Services.GetService<IRetrievalCache>());
    }

    [Theory]
    [InlineData("Api")]
    [InlineData("Worker")]
    public void SplitRole_DoesNotRegisterRetrievalCache_ToBlockDbAdminOverrides(string role)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Runtime:Role", role);
            b.UseSetting("Hemou:BlobStore:AllowSharedLocalVolumeInSplitRole", "true");
        });

        using var client = factory.CreateClient();
        Assert.Null(factory.Services.GetService<IRetrievalCache>());
    }

    [Fact]
    public async Task RoleApi_PutAdminSettings_RejectsEnablingRetrievalCache()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Runtime:Role", "Api");
            b.UseSetting("Hemou:BlobStore:AllowSharedLocalVolumeInSplitRole", "true");
        });

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestJwtTokenIssuer.IssueToken("admin-user", ["Admin"]));

        using var response = await client.PutAsJsonAsync(
            "/api/admin/settings",
            new AdminSettingsDto(false, ["eng"], 52_428_800, 60, 512, RetrievalCacheEnabled: true, 60));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("split-role", body, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Api")]
    [InlineData("Worker")]
    public void SplitRole_WithLocalFileSystemBlobStore_FailsFastByDefault(string role)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Runtime:Role", role);
            b.UseSetting("Hemou:BlobStore:Provider", "LocalFileSystem");
            b.UseSetting("Hemou:BlobStore:LocalRootPath", Path.Combine(_tempRoot, "blobs"));
        });

        var ex = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());
        Assert.Contains("LocalFileSystem", ex.Message, StringComparison.Ordinal);
        Assert.Contains("AllowSharedLocalVolumeInSplitRole", ex.Message, StringComparison.Ordinal);
        Assert.Contains("S3", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Api")]
    [InlineData("Worker")]
    public void SplitRole_WithLocalFileSystemBlobStore_SucceedsWhenSharedLocalVolumeOptedIn(string role)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Runtime:Role", role);
            b.UseSetting("Hemou:BlobStore:Provider", "LocalFileSystem");
            b.UseSetting("Hemou:BlobStore:LocalRootPath", Path.Combine(_tempRoot, "shared-blobs"));
            b.UseSetting("Hemou:BlobStore:AllowSharedLocalVolumeInSplitRole", "true");
        });

        using var client = factory.CreateClient();
        var blobOptions = factory.Services.GetRequiredService<IOptions<BlobStoreOptions>>().Value;
        Assert.True(blobOptions.AllowSharedLocalVolumeInSplitRole);
    }

    [Theory]
    [InlineData("Api")]
    [InlineData("Worker")]
    public void SplitRole_WithS3BlobStore_StartsCleanly(string role)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Runtime:Role", role);
            b.UseSetting("Hemou:BlobStore:Provider", "S3");
            b.UseSetting("Hemou:BlobStore:S3:ServiceUrl", "http://127.0.0.1:8333");
            b.UseSetting("Hemou:BlobStore:S3:BucketName", "hemou-blobs");
            b.UseSetting("Hemou:BlobStore:S3:AccessKey", "s3_access_key_nonweak");
            b.UseSetting("Hemou:BlobStore:S3:SecretKey", "s3_secret_key_nonweak");
        });

        using var client = factory.CreateClient();
        var blobOptions = factory.Services.GetRequiredService<IOptions<BlobStoreOptions>>().Value;
        Assert.Equal("S3", blobOptions.Provider);
    }
}

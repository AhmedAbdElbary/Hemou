using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Dapper;
using Hemou.Api.Tests.Fakes;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Api.Tests;

[Collection(ApiPostgresCollection.Name)]
public sealed class RuntimeRolePostgresTests(ApiPostgresFixture postgres) : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-role-pg-tests-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task RoleApi_ReadinessIsHealthy_WhileIngestionWorkerStatusReportsNoWorkerRunning()
    {
        var blobDir = Path.Combine(_tempRoot, "blobs");
        Directory.CreateDirectory(blobDir);

        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            b.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            b.UseSetting("Hemou:BlobStore:Provider", "LocalFileSystem");
            b.UseSetting("Hemou:BlobStore:LocalRootPath", blobDir);
            b.UseSetting("Hemou:BlobStore:AllowSharedLocalVolumeInSplitRole", "true");
            b.UseSetting("Hemou:Runtime:Role", "Api");
        });

        var workerStatus = factory.Services.GetRequiredService<IngestionWorkerStatus>();
        Assert.False(workerStatus.IsEnabled);
        Assert.False(workerStatus.IsRunning);

        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/api/health");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("Healthy", doc.RootElement.GetProperty("status").GetString());
        Assert.False(doc.RootElement.GetProperty("components").TryGetProperty("workers", out _));
    }

    [Fact]
    public async Task RoleApi_GetAdminSettings_ReportsEffectiveDisabledRetrievalCache_EvenWhenDbRowIsTrue()
    {
        var blobDir = Path.Combine(_tempRoot, "blobs-settings");
        Directory.CreateDirectory(blobDir);

        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            b.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            b.UseSetting("Hemou:BlobStore:Provider", "LocalFileSystem");
            b.UseSetting("Hemou:BlobStore:LocalRootPath", blobDir);
            b.UseSetting("Hemou:BlobStore:AllowSharedLocalVolumeInSplitRole", "true");
            b.UseSetting("Hemou:Runtime:Role", "Api");
        });

        using var client = factory.CreateClient();
        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync(
                """
                INSERT INTO hemou_meta.admin_settings
                    (id, ocr_enabled, ocr_languages, max_upload_bytes, worker_timeout_seconds, worker_memory_mb, retrieval_cache_enabled, retrieval_cache_ttl_seconds, updated_at)
                VALUES
                    (1, false, ARRAY['eng'], 52428800, 60, 512, true, 60, now())
                ON CONFLICT (id) DO UPDATE SET retrieval_cache_enabled = true, updated_at = now();
                """);
        }

        try
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                TestJwtTokenIssuer.IssueToken("admin-user", ["Admin"]));

            using var response = await client.GetAsync("/api/admin/settings");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            Assert.False(doc.RootElement.GetProperty("retrievalCacheEnabled").GetBoolean());
        }
        finally
        {
            await using var cleanupConn = new NpgsqlConnection(postgres.ConnectionString);
            await cleanupConn.OpenAsync();
            await cleanupConn.ExecuteAsync("DELETE FROM hemou_meta.admin_settings WHERE id = 1;");
        }
    }
}

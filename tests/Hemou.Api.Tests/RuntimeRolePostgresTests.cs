using System.Net;
using System.Text.Json;
using Hemou.Api.Tests.Fakes;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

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
}

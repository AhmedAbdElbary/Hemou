using System.Text;
using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Knowledge.Storage;
using Hemou.Infrastructure.Persistence;
using Hemou.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class BlobGarbageCollectorTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-gc-{Guid.NewGuid():N}");
    private ServiceProvider _provider = null!;

    public Task InitializeAsync()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = postgres.ConnectionString,
                ["Hemou:Persistence:RunMigrationsOnStartup"] = "true",
                ["Hemou:BlobStore:Provider"] = "LocalFileSystem",
                ["Hemou:BlobStore:LocalRootPath"] = _tempRoot,
                ["Hemou:BlobStore:GcBatchSize"] = "50"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHemouPersistence(config);
        services.AddHemouKnowledgeStorage(config);
        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<DbMigrationRunner>().RunMigrations();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public async Task CollectAsync_RemovesUnreferencedBlobsFromDbAndDisk_AndKeepsReferencedBlobs()
    {
        var blobStore = _provider.GetRequiredService<IBlobStore>();
        var referencedDesc = await blobStore.PutAsync(new MemoryStream(Encoding.UTF8.GetBytes($"keep-{Guid.NewGuid()}")));
        var unreferencedDesc = await blobStore.PutAsync(new MemoryStream(Encoding.UTF8.GetBytes($"drop-{Guid.NewGuid()}")));

        using (var scope = _provider.CreateScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IStoredBlobRepository>();
            var db = scope.ServiceProvider.GetRequiredService<HemouWriteDbContext>();

            repo.Add(StoredBlob.Create(referencedDesc.Hash, referencedDesc.Size, MimeType.Parse("text/plain"), initialReferenceCount: 1));
            repo.Add(StoredBlob.Create(unreferencedDesc.Hash, unreferencedDesc.Size, MimeType.Parse("text/plain"), initialReferenceCount: 0));
            await db.SaveChangesAsync();
        }

        using (var scope = _provider.CreateScope())
        {
            var gc = scope.ServiceProvider.GetRequiredService<BlobGarbageCollector>();
            var deleted = await gc.CollectAsync();
            Assert.True(deleted >= 1);
        }

        Assert.True(await blobStore.ExistsAsync(referencedDesc.Hash));
        Assert.False(await blobStore.ExistsAsync(unreferencedDesc.Hash));

        using (var scope = _provider.CreateScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IStoredBlobRepository>();
            Assert.NotNull(await repo.GetAsync(referencedDesc.Hash));
            Assert.Null(await repo.GetAsync(unreferencedDesc.Hash));
        }
    }

    [Fact]
    public async Task CollectAsync_WhenCommitFails_DoesNotDeleteBlobBytes()
    {
        var blobStore = _provider.GetRequiredService<IBlobStore>();
        var unreferencedDesc = await blobStore.PutAsync(new MemoryStream(Encoding.UTF8.GetBytes($"rollback-{Guid.NewGuid()}")));

        using (var scope = _provider.CreateScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IStoredBlobRepository>();
            var db = scope.ServiceProvider.GetRequiredService<HemouWriteDbContext>();
            repo.Add(StoredBlob.Create(unreferencedDesc.Hash, unreferencedDesc.Size, MimeType.Parse("text/plain"), initialReferenceCount: 0));
            await db.SaveChangesAsync();
        }

        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HemouWriteDbContext>();
            var failingUow = new FailingCommitUnitOfWork(scope.ServiceProvider.GetRequiredService<IUnitOfWork>());
            var gc = new BlobGarbageCollector(
                db,
                failingUow,
                blobStore,
                scope.ServiceProvider.GetRequiredService<IOptions<BlobStoreOptions>>(),
                NullLogger<BlobGarbageCollector>.Instance);

            await Assert.ThrowsAsync<InvalidOperationException>(() => gc.CollectAsync());
        }

        Assert.True(await blobStore.ExistsAsync(unreferencedDesc.Hash));
    }

    private sealed class FailingCommitUnitOfWork(IUnitOfWork inner) : IUnitOfWork
    {
        public Task BeginAsync(CancellationToken cancellationToken = default) => inner.BeginAsync(cancellationToken);
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => inner.SaveChangesAsync(cancellationToken);
        public Task CommitAsync(CancellationToken cancellationToken = default) => throw new InvalidOperationException("Simulated commit failure.");
        public Task RollbackAsync(CancellationToken cancellationToken = default) => inner.RollbackAsync(cancellationToken);
        public IReadOnlyCollection<IDomainEvent> CollectAndClearDomainEvents() => inner.CollectAndClearDomainEvents();
    }
}

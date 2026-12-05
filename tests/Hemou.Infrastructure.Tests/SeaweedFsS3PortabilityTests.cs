using System.Text;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Hemou.Infrastructure.Knowledge.Storage;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

public sealed class SeaweedFsS3PortabilityTests : IAsyncLifetime
{
    private readonly IContainer _seaweed = new ContainerBuilder("chrislusf/seaweedfs:3.79")
        .WithCommand("server", "-s3", "-s3.port=8333")
        .WithPortBinding(8333, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(8333))
        .Build();

    private IAmazonS3? _s3Client;

    public async Task InitializeAsync()
    {
        await _seaweed.StartAsync();
        var port = _seaweed.GetMappedPublicPort(8333);
        _s3Client = new AmazonS3Client(
            new BasicAWSCredentials("any", "any"),
            new AmazonS3Config
            {
                ServiceURL = $"http://127.0.0.1:{port}",
                ForcePathStyle = true
            });

        await _s3Client.PutBucketAsync(new PutBucketRequest { BucketName = "hemou-blobs" });
    }

    public async Task DisposeAsync()
    {
        _s3Client?.Dispose();
        await _seaweed.DisposeAsync();
    }

    [Fact]
    public async Task S3BlobStore_PutExistsReadDelete_WorksAgainstSeaweedFs()
    {
        Assert.NotNull(_s3Client);
        var opts = Options.Create(new BlobStoreOptions
        {
            Provider = "S3",
            S3 = new S3BlobStoreOptions { BucketName = "hemou-blobs" }
        });

        var store = new S3BlobStore(_s3Client, opts);
        var payload = Encoding.UTF8.GetBytes("SeaweedFS portability verification payload");

        await using var putStream = new MemoryStream(payload);
        var desc = await store.PutAsync(putStream);
        Assert.False(desc.AlreadyExisted);
        Assert.True(await store.ExistsAsync(desc.Hash));

        // Deduplication on second put
        await using var dupStream = new MemoryStream(payload);
        var dupDesc = await store.PutAsync(dupStream);
        Assert.True(dupDesc.AlreadyExisted);
        Assert.Equal(desc.Hash, dupDesc.Hash);

        // Read back
        await using var readStream = await store.OpenReadAsync(desc.Hash);
        using var ms = new MemoryStream();
        await readStream.CopyToAsync(ms);
        Assert.Equal(payload, ms.ToArray());

        // Delete
        await store.DeleteAsync(desc.Hash);
        Assert.False(await store.ExistsAsync(desc.Hash));
    }
}

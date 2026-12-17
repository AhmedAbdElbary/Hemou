using System.Text;
using Hemou.Infrastructure.Knowledge.Storage;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

public sealed class S3BlobStoreTests
{
    [Fact]
    public async Task PutAsync_SameBytesTwice_UsesHashKeyAndDeduplicatesViaHead()
    {
        var s3Client = FakeAmazonS3Proxy.Create(out var fakeS3);
        var store = new S3BlobStore(s3Client, Options.Create(new BlobStoreOptions
        {
            Provider = "S3",
            S3 = new S3BlobStoreOptions
            {
                ServiceUrl = "http://localhost:8333",
                BucketName = "hemou-blobs",
                AccessKey = "k",
                SecretKey = "s"
            }
        }));

        var bytes = Encoding.UTF8.GetBytes("s3 content-addressed");
        await using var firstStream = new MemoryStream(bytes);
        var first = await store.PutAsync(firstStream);

        await using var secondStream = new MemoryStream(bytes);
        var second = await store.PutAsync(secondStream);

        Assert.False(first.AlreadyExisted);
        Assert.True(second.AlreadyExisted);
        Assert.Equal(first.Hash, second.Hash);
        Assert.Equal(1, fakeS3.PutCount);
        Assert.True(fakeS3.Objects.ContainsKey(first.Hash.Value));
        Assert.True(await store.ExistsAsync(first.Hash));

        await store.DeleteAsync(first.Hash);
        Assert.False(await store.ExistsAsync(first.Hash));
    }
}

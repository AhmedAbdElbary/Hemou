using System.Text;
using Hemou.Infrastructure.Knowledge.Storage;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

public sealed class LocalFileSystemBlobStoreTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-blobs-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public async Task PutAsync_SameBytesTwice_DeduplicatesOnDisk_AndSetsAlreadyExisted()
    {
        var store = CreateStore();
        var bytes = Encoding.UTF8.GetBytes("hello content-addressed blob");

        await using var firstStream = new MemoryStream(bytes);
        var first = await store.PutAsync(firstStream);

        await using var secondStream = new MemoryStream(bytes);
        var second = await store.PutAsync(secondStream);

        Assert.False(first.AlreadyExisted);
        Assert.True(second.AlreadyExisted);
        Assert.Equal(first.Hash, second.Hash);
        Assert.Equal(bytes.Length, first.Size.Value);
        Assert.True(await store.ExistsAsync(first.Hash));

        var files = Directory.GetFiles(_tempRoot, "*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}.tmp{Path.DirectorySeparatorChar}"))
            .ToArray();
        Assert.Single(files);

        await using var readStream = await store.OpenReadAsync(first.Hash);
        using var ms = new MemoryStream();
        await readStream.CopyToAsync(ms);
        Assert.Equal(bytes, ms.ToArray());
    }

    [Theory]
    [InlineData("../../etc/passwd")]
    [InlineData("..\\..\\secret")]
    [InlineData("not-a-valid-hash")]
    public void ResolveSafePath_MaliciousHash_IsRejected(string maliciousHash)
    {
        var store = CreateStore();
        Assert.Throws<ArgumentException>(() => store.ResolveSafePath(maliciousHash));
    }

    private LocalFileSystemBlobStore CreateStore() =>
        new(Options.Create(new BlobStoreOptions
        {
            Provider = "LocalFileSystem",
            LocalRootPath = _tempRoot
        }));
}

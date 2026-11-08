using System.Security.Cryptography;
using Hemou.Application.Knowledge;
using Hemou.Domain.Knowledge;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Storage;

public sealed class LocalFileSystemBlobStore : IBlobStore
{
    private readonly string _rootFullPath;

    public LocalFileSystemBlobStore(IOptions<BlobStoreOptions> options)
    {
        var rootPath = options.Value.LocalRootPath
            ?? throw new InvalidOperationException("LocalRootPath is not configured.");
        _rootFullPath = Path.GetFullPath(rootPath);
    }

    public async Task<BlobDescriptor> PutAsync(Stream content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        Directory.CreateDirectory(_rootFullPath);
        var tempDir = Path.Combine(_rootFullPath, ".tmp");
        Directory.CreateDirectory(tempDir);
        var tempFile = Path.Combine(tempDir, $"{Guid.NewGuid():N}.tmp");

        long totalBytes = 0;
        string hashHex;

        try
        {
            using (var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                await using (var fs = new FileStream(tempFile, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81_920, useAsync: true))
                {
                    var buffer = new byte[81_920];
                    int bytesRead;
                    while ((bytesRead = await content.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        hasher.AppendData(buffer, 0, bytesRead);
                        await fs.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                        totalBytes += bytesRead;
                    }
                }

                hashHex = Convert.ToHexStringLower(hasher.GetHashAndReset());
            }

            var hash = BlobHash.Parse(hashHex);
            var targetPath = ResolveSafePath(hash.Value);
            if (File.Exists(targetPath))
            {
                File.Delete(tempFile);
                return new BlobDescriptor(hash, ByteSize.From(totalBytes), AlreadyExisted: true);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            try
            {
                File.Move(tempFile, targetPath, overwrite: false);
                return new BlobDescriptor(hash, ByteSize.From(totalBytes), AlreadyExisted: false);
            }
            catch (IOException) when (File.Exists(targetPath))
            {
                File.Delete(tempFile);
                return new BlobDescriptor(hash, ByteSize.From(totalBytes), AlreadyExisted: true);
            }
        }
        catch
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
            throw;
        }
    }

    public Task<Stream> OpenReadAsync(BlobHash hash, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(hash);
        var path = ResolveSafePath(hash.Value);
        Stream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81_920, useAsync: true);
        return Task.FromResult(stream);
    }

    public Task<bool> ExistsAsync(BlobHash hash, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(hash);
        var path = ResolveSafePath(hash.Value);
        return Task.FromResult(File.Exists(path));
    }

    public Task DeleteAsync(BlobHash hash, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(hash);
        var path = ResolveSafePath(hash.Value);
        if (File.Exists(path))
            File.Delete(path);
        return Task.CompletedTask;
    }

    public string ResolveSafePath(string rawHash)
    {
        var validated = BlobHash.Parse(rawHash);
        var prefix = validated.Value[..2];
        var combined = Path.Combine(_rootFullPath, prefix, validated.Value);
        var fullPath = Path.GetFullPath(combined);

        var rootPrefix = _rootFullPath.EndsWith(Path.DirectorySeparatorChar)
            ? _rootFullPath
            : _rootFullPath + Path.DirectorySeparatorChar;

        if (!fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("Resolved blob path escapes the configured storage root.");

        return fullPath;
    }
}

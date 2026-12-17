using Hemou.Application.SoftwareKnowledge;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class FileSystemCodeSnapshotStore(
    IOptionsMonitor<CodeKnowledgeOptions> optionsMonitor) : ICodeSnapshotStore
{
    public async Task<string> SaveSnapshotAsync(
        Guid repositoryId,
        string commitSha,
        string relativePath,
        string blobHash,
        ReadOnlyMemory<byte> content,
        CancellationToken cancellationToken = default)
    {
        var root = Path.GetFullPath(optionsMonitor.CurrentValue.SnapshotRoot);
        var shard = blobHash.Length >= 4 ? blobHash[..2] : "00";
        var key = $"{shard}/{blobHash}";
        var fullPath = ResolveSafePath(root, key);

        var dir = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(dir);

        if (!File.Exists(fullPath))
        {
            var tempPath = fullPath + $".tmp.{Guid.NewGuid():N}";
            await File.WriteAllBytesAsync(tempPath, content.ToArray(), cancellationToken);
            File.Move(tempPath, fullPath, overwrite: true);
        }

        return key;
    }

    public async Task<byte[]?> ReadSnapshotAsync(
        string blobStorageKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(blobStorageKey))
            return null;

        var root = Path.GetFullPath(optionsMonitor.CurrentValue.SnapshotRoot);
        var fullPath = ResolveSafePath(root, blobStorageKey);
        if (!File.Exists(fullPath))
            return null;

        return await File.ReadAllBytesAsync(fullPath, cancellationToken);
    }

    private static string ResolveSafePath(string root, string relativeKey)
    {
        var normalized = relativeKey.Replace('\\', '/').TrimStart('/');
        var combined = Path.GetFullPath(Path.Combine(root, normalized));
        var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;

        if (!combined.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Snapshot storage key escaped root directory.");

        return combined;
    }
}

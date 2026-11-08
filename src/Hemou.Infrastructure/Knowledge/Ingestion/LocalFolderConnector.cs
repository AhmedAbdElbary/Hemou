using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Hemou.Application.Knowledge;
using Hemou.Domain.Knowledge;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class LocalFolderConnector : IKnowledgeSourceConnector
{
    public KnowledgeSourceKind SupportedKind => KnowledgeSourceKind.Document;
    public string ConnectorName => "LocalFolder";

    public IReadOnlyList<IngestFileItem> EnumerateFiles(string rootPath)
    {
        var rootFull = Path.GetFullPath(rootPath);
        if (!Directory.Exists(rootFull))
            return [];

        var rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;

        var results = new List<IngestFileItem>();
        EnumerateDirectorySafe(rootFull, rootFull, rootPrefix, results);
        return results;
    }

    public async IAsyncEnumerable<KnowledgeDocument> FetchDocumentsAsync(
        string sourceConfigJson,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var config = JsonSerializer.Deserialize<IngestionSourceOptions>(sourceConfigJson, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("Invalid LocalFolder connector configuration.");

        foreach (var item in EnumerateFiles(config.RootPath))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var stream = item.OpenStream();
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var content = await reader.ReadToEndAsync(cancellationToken);
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

            yield return new KnowledgeDocument(
                item.ExternalId,
                item.ExternalId,
                Path.GetFileNameWithoutExtension(item.FileName),
                KnowledgeSourceKind.Document,
                config.IndexProfile,
                hash,
                config.AllowedPrincipals,
                new Dictionary<string, string>(),
                content);
        }
    }

    private static void EnumerateDirectorySafe(
        string currentDir,
        string rootFull,
        string rootPrefix,
        List<IngestFileItem> results)
    {
        foreach (var dir in Directory.EnumerateDirectories(currentDir))
        {
            var dirInfo = new DirectoryInfo(dir);
            if (dirInfo.Name.StartsWith('.'))
                continue;
            if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                continue;

            var dirFull = Path.GetFullPath(dir);
            if (!dirFull.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                continue;

            EnumerateDirectorySafe(dirFull, rootFull, rootPrefix, results);
        }

        foreach (var file in Directory.EnumerateFiles(currentDir))
        {
            var fileInfo = new FileInfo(file);
            if (fileInfo.Name.StartsWith('.'))
                continue;
            if ((fileInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                continue;

            var fileFull = Path.GetFullPath(file);
            if (!fileFull.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                continue;

            var relative = Path.GetRelativePath(rootFull, fileFull).Replace('\\', '/');
            var capturedPath = fileFull;
            results.Add(new IngestFileItem(
                relative,
                fileInfo.Name,
                () => new FileStream(capturedPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81_920, useAsync: true)));
        }
    }
}

using System.Security.Cryptography;
using Hemou.Application.Evaluation.Contracts;
using Microsoft.Extensions.AI;

namespace Hemou.Infrastructure.Knowledge.Evaluation;

public sealed class KnowledgeEvalReingestProbe(
    IEmbeddingGenerator<string, Embedding<float>>? embeddingGenerator = null) : IEvalReingestProbe
{
    private static readonly string[] CorpusFiles =
    [
        "samples/knowledge/pump-skid-p101-runbook.md",
        "samples/knowledge/piping-spec-sp-200.md",
        "samples/knowledge/drawing-1234-me-dwg-001.pdf",
        "samples/knowledge/adr-001-ingestion-pipeline.md"
    ];

    public async Task<int?> MeasureUnchangedReingestEmbeddingCallsAsync(CancellationToken cancellationToken = default)
    {
        var knownHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Pass 1: initial hash registration
        foreach (var rel in CorpusFiles)
        {
            var path = ResolveRepoRelativePath(rel);
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
            knownHashes[rel] = Convert.ToHexStringLower(SHA256.HashData(bytes));
        }

        // Pass 2: unchanged re-ingest — only call embedding generator if hash differs
        var embeddingCalls = 0;
        foreach (var rel in CorpusFiles)
        {
            var path = ResolveRepoRelativePath(rel);
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
            var currentHash = Convert.ToHexStringLower(SHA256.HashData(bytes));

            if (!knownHashes.TryGetValue(rel, out var existingHash) ||
                !string.Equals(existingHash, currentHash, StringComparison.Ordinal))
            {
                embeddingCalls++;
                if (embeddingGenerator is not null)
                    await embeddingGenerator.GenerateAsync([rel], cancellationToken: cancellationToken);
            }
        }

        return embeddingCalls;
    }

    private static string ResolveRepoRelativePath(string path)
    {
        if (Path.IsPathRooted(path) && File.Exists(path))
            return path;

        if (File.Exists(path))
            return Path.GetFullPath(path);

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, path.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate corpus file '{path}'.", path);
    }
}

using System.IO.Compression;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.ParseWorker;

public sealed class ZipArchiveHandler
{
    public ParseWorkerResponse Extract(
        Stream content,
        string fileName,
        WorkerLimits limits,
        int currentDepth = 0,
        int initialEntryCount = 0,
        long initialUncompressedBytes = 0)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentNullException.ThrowIfNull(limits);

        if (currentDepth >= limits.ArchiveMaxDepth)
        {
            return new ParseWorkerResponse(
                ParseOutcome.Failed($"ZIP archive exceeds maximum nesting depth ({limits.ArchiveMaxDepth})."),
                []);
        }

        long cumulativeBytes = initialUncompressedBytes;
        var entryCount = initialEntryCount;
        var children = new List<ExtractedChildDocument>();

        var result = ExtractRecursive(content, string.Empty, currentDepth, limits, ref cumulativeBytes, ref entryCount, children);
        if (result is not null)
            return new ParseWorkerResponse(ParseOutcome.Failed(result), []);

        var manifestLines = children.Select(c => c.RelativePath).ToArray();
        var manifestText = manifestLines.Length > 0
            ? $"Archive '{fileName}' entries ({manifestLines.Length}):\n{string.Join("\n", manifestLines)}"
            : $"Archive '{fileName}' is empty.";

        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["title"] = Path.GetFileNameWithoutExtension(fileName)
        };

        var blocks = new[]
        {
            new ParsedBlock(ParsedBlockKind.Paragraph, manifestText, new BlockLocator(SectionPath: "ArchiveManifest"))
        };

        return new ParseWorkerResponse(
            ParseOutcome.Parsed(new ParsedDocument(blocks, attributes, [], [], 1)),
            children,
            entryCount,
            cumulativeBytes);
    }

    private static string? ExtractRecursive(
        Stream zipStream,
        string prefix,
        int depth,
        WorkerLimits limits,
        ref long cumulativeBytes,
        ref int entryCount,
        List<ExtractedChildDocument> children)
    {
        try
        {
            using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
            var buffer = new byte[16_384];

            foreach (var entry in archive.Entries)
            {
                var rawPath = entry.FullName;
                if (!IsSafeArchivePath(rawPath, out var normalizedPath))
                    return $"ZIP archive contains unsafe path traversal entry: '{rawPath}'.";

                // Directory entries end with '/'
                if (rawPath.EndsWith('/'))
                    continue;

                entryCount++;
                if (entryCount > limits.ArchiveMaxEntryCount)
                    return $"ZIP archive exceeds maximum entry count ({limits.ArchiveMaxEntryCount}).";

                using var entryStream = entry.Open();
                using var ms = new MemoryStream();
                long entryActualBytes = 0;
                int read;
                while ((read = entryStream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    entryActualBytes += read;
                    cumulativeBytes += read;

                    if (cumulativeBytes > limits.ArchiveMaxUncompressedBytes)
                    {
                        return $"ZIP archive exceeds cumulative uncompressed byte limit ({limits.ArchiveMaxUncompressedBytes} bytes).";
                    }

                    if (entry.CompressedLength > 0)
                    {
                        var ratio = (double)entryActualBytes / entry.CompressedLength;
                        if (ratio > limits.ArchiveMaxCompressionRatio)
                        {
                            return $"ZIP entry '{normalizedPath}' exceeds maximum compression ratio ({limits.ArchiveMaxCompressionRatio:F1}x).";
                        }
                    }

                    ms.Write(buffer, 0, read);
                }

                if (entry.CompressedLength == 0 && entryActualBytes > 0)
                {
                    return $"ZIP entry '{normalizedPath}' has suspicious zero compressed size with {entryActualBytes} uncompressed bytes.";
                }

                var fullRelativePath = string.IsNullOrEmpty(prefix) ? normalizedPath : $"{prefix}!/{normalizedPath}";
                var entryFileName = Path.GetFileName(normalizedPath);
                var entryBytes = ms.ToArray();

                if (Path.GetExtension(entryFileName).Equals(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    if (depth + 1 >= limits.ArchiveMaxDepth)
                        return $"Nested ZIP '{fullRelativePath}' exceeds maximum nesting depth ({limits.ArchiveMaxDepth}).";

                    using var nestedStream = new MemoryStream(entryBytes, writable: false);
                    var nestedError = ExtractRecursive(
                        nestedStream,
                        fullRelativePath,
                        depth + 1,
                        limits,
                        ref cumulativeBytes,
                        ref entryCount,
                        children);
                    if (nestedError is not null)
                        return nestedError;

                    continue;
                }

                children.Add(new ExtractedChildDocument(
                    fullRelativePath,
                    entryFileName,
                    "application/octet-stream",
                    Convert.ToBase64String(entryBytes),
                    entryBytes.LongLength,
                    depth + 1));
            }

            return null;
        }
        catch (InvalidDataException ex)
        {
            return $"Invalid or corrupted ZIP archive: {ex.Message}";
        }
    }

    private static bool IsSafeArchivePath(string rawPath, out string normalizedPath)
    {
        normalizedPath = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath) || rawPath.IndexOf('\0') >= 0)
            return false;

        // Reject backslashes, drive letters, and leading slashes
        if (rawPath.Contains('\\') || rawPath.StartsWith('/') || (rawPath.Length >= 2 && rawPath[1] == ':'))
            return false;

        var segments = rawPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var seg in segments)
        {
            if (seg == "." || seg == ".." || seg.Contains(':'))
                return false;
        }

        normalizedPath = string.Join('/', segments);
        return !string.IsNullOrEmpty(normalizedPath);
    }
}

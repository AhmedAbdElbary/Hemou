using System.IO.Compression;
using System.Text;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Parsing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

public sealed class ZipArchiveSecurityTests
{
    private static readonly FormatDefinition ZipFormat = new(
        "zip",
        [".zip"],
        ["application/zip"],
        true,
        null,
        "ZipArchive");

    [Fact]
    public async Task ValidZip_ExtractsEntriesAsChildDocuments()
    {
        var zipBytes = BuildZip(("docs/readme.txt", Encoding.UTF8.GetBytes("Pump manual")), ("notes.md", Encoding.UTF8.GetBytes("# Notes")));
        var client = CreateClient();

        await using var stream = new MemoryStream(zipBytes);
        var res = await client.ExtractAsync(stream, new ParseRequest("bundle.zip", ZipFormat));

        Assert.Equal(ParseStatus.Parsed, res.Outcome.Status);
        Assert.Equal(2, res.Children.Count);
        Assert.Contains(res.Children, c => c.RelativePath == "docs/readme.txt" && c.FileName == "readme.txt");
        Assert.Contains(res.Children, c => c.RelativePath == "notes.md" && c.FileName == "notes.md");
    }

    [Fact]
    public async Task ZipBomb_ExceedingCompressionRatio_IsRejected()
    {
        // Highly compressible 200 KB of zeros -> > 100x ratio
        var zeros = new byte[200_000];
        var zipBytes = BuildZip(("bomb.txt", zeros));
        var client = CreateClient(new ArchiveOptions { MaxCompressionRatio = 50.0 });

        await using var stream = new MemoryStream(zipBytes);
        var res = await client.ExtractAsync(stream, new ParseRequest("ratio-bomb.zip", ZipFormat));

        Assert.Equal(ParseStatus.Failed, res.Outcome.Status);
        Assert.Contains("compression ratio", res.Outcome.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(res.Children);
    }

    [Fact]
    public async Task ZipBomb_ExceedingCumulativeUncompressedBytes_IsRejected()
    {
        var payload = new byte[4096];
        Random.Shared.NextBytes(payload);
        var zipBytes = BuildZip(("a.bin", payload), ("b.bin", payload));
        var client = CreateClient(new ArchiveOptions { MaxUncompressedBytes = 5000, MaxCompressionRatio = 1000.0 });

        await using var stream = new MemoryStream(zipBytes);
        var res = await client.ExtractAsync(stream, new ParseRequest("size-bomb.zip", ZipFormat));

        Assert.Equal(ParseStatus.Failed, res.Outcome.Status);
        Assert.Contains("uncompressed byte limit", res.Outcome.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(res.Children);
    }

    [Fact]
    public async Task ZipBomb_ExceedingMaxEntryCount_IsRejected()
    {
        var entries = Enumerable.Range(1, 6)
            .Select(i => ($"file{i}.txt", Encoding.UTF8.GetBytes($"item {i}")))
            .ToArray();
        var zipBytes = BuildZip(entries);
        var client = CreateClient(new ArchiveOptions { MaxEntryCount = 5 });

        await using var stream = new MemoryStream(zipBytes);
        var res = await client.ExtractAsync(stream, new ParseRequest("many-entries.zip", ZipFormat));

        Assert.Equal(ParseStatus.Failed, res.Outcome.Status);
        Assert.Contains("entry count", res.Outcome.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task NestedZip_ExceedingMaxDepth_IsRejected()
    {
        var innerZip = BuildZip(("leaf.txt", Encoding.UTF8.GetBytes("deep")));
        var midZip = BuildZip(("inner.zip", innerZip));
        var outerZip = BuildZip(("mid.zip", midZip));
        var client = CreateClient(new ArchiveOptions { MaxDepth = 2 });

        await using var stream = new MemoryStream(outerZip);
        var res = await client.ExtractAsync(stream, new ParseRequest("deep.zip", ZipFormat));

        Assert.Equal(ParseStatus.Failed, res.Outcome.Status);
        Assert.Contains("depth", res.Outcome.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("../../etc/passwd")]
    [InlineData("/etc/passwd")]
    [InlineData("C:\\Windows\\win.ini")]
    [InlineData("subdir\\..\\secret.txt")]
    public async Task ZipWithPathTraversal_IsRejected(string maliciousEntryName)
    {
        var zipBytes = BuildZip((maliciousEntryName, Encoding.UTF8.GetBytes("pwned")));
        var client = CreateClient();

        await using var stream = new MemoryStream(zipBytes);
        var res = await client.ExtractAsync(stream, new ParseRequest("traversal.zip", ZipFormat));

        Assert.Equal(ParseStatus.Failed, res.Outcome.Status);
        Assert.Contains("path traversal", res.Outcome.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(res.Children);
    }

    private static IsolatedParseWorkerClient CreateClient(ArchiveOptions? archiveOptions = null) =>
        new(
            Options.Create(new ParsingOptions()),
            Options.Create(archiveOptions ?? new ArchiveOptions()),
            Options.Create(new FormatRegistryOptions
            {
                DefaultMaxBytes = 52_428_800,
                ParseTimeoutSeconds = 30,
                MaxPages = 500,
                SniffHeadBytes = 512
            }),
            NullLogger<IsolatedParseWorkerClient>.Instance);

    private static byte[] BuildZip(params (string Name, byte[] Content)[] entries)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                using var es = entry.Open();
                es.Write(content, 0, content.Length);
            }
        }
        return ms.ToArray();
    }
}

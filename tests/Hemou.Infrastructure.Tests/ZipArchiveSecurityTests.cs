using System.IO.Compression;
using System.Text;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Extraction;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Application.Knowledge.Revisions;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Chunking;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Review;
using Hemou.Infrastructure.Knowledge.Chunking;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Parsing;
using Hemou.SharedKernel;
using Mediator;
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

    [Fact]
    public async Task MixedFormatLineage_ZipToEmlToZip_ExceedingDepthOrCumulativeBytes_IsRejected()
    {
        // Build ZIP -> EML -> ZIP -> leaf.txt (depth 0 -> 1 -> 2)
        var innerZip = BuildZip(("leaf.txt", Encoding.UTF8.GetBytes(new string('A', 600))));
        var emlBytes = BuildEmlWithZipAttachment("nested.zip", innerZip);
        var outerZip = BuildZip(("msg.eml", emlBytes));

        // 1. Exceeding MaxDepth = 2 (depth 0 = outer.zip, depth 1 = msg.eml, depth 2 = nested.zip >= MaxDepth)
        var depthClient = CreateClient(new ArchiveOptions { MaxDepth = 2, MaxUncompressedBytes = 1_000_000 });
        var depthDocRepo = await RunMixedLineageIngestAsync(outerZip, depthClient);
        var depthNested = depthDocRepo.First(d => d.ExternalId == "outer.zip!/msg.eml!/nested.zip");
        Assert.Equal(DocumentStatus.Failed, depthNested.Status);
        Assert.Contains("depth", depthNested.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(depthDocRepo, d => d.ExternalId.EndsWith("leaf.txt", StringComparison.Ordinal));

        // 2. Exceeding cumulative uncompressed bytes across ZIP -> EML -> ZIP
        var byteClient = CreateClient(new ArchiveOptions { MaxDepth = 5, MaxUncompressedBytes = 1200 });
        var byteDocRepo = await RunMixedLineageIngestAsync(outerZip, byteClient);
        Assert.Contains(byteDocRepo, d => d.Status == DocumentStatus.Failed &&
            (d.ErrorMessage?.Contains("cumulative", StringComparison.OrdinalIgnoreCase) ?? false));
    }

    [Fact]
    public async Task MixedFormatLineage_ZipToZipToEmlToZip_PreservesExactDepthAndRejectsAtMaxDepth3()
    {
        // Depth 0: outer.zip -> Depth 1: mid.zip -> Depth 2: msg.eml -> Depth 3: inner.zip (rejected when MaxDepth = 3)
        var deepestZip = BuildZip(("leaf.txt", Encoding.UTF8.GetBytes("deep leaf")));
        var emlBytes = BuildEmlWithZipAttachment("inner.zip", deepestZip);
        var midZip = BuildZip(("msg.eml", emlBytes));
        var outerZip = BuildZip(("mid.zip", midZip));

        var client = CreateClient(new ArchiveOptions { MaxDepth = 3, MaxUncompressedBytes = 1_000_000 });
        var docs = await RunMixedLineageIngestAsync(outerZip, client);

        var rejectedInner = docs.First(d => d.ExternalId == "outer.zip!/mid.zip!/msg.eml!/inner.zip");
        Assert.Equal(DocumentStatus.Failed, rejectedInner.Status);
        Assert.Contains("depth", rejectedInner.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(docs, d => d.ExternalId.EndsWith("leaf.txt", StringComparison.Ordinal));
    }

    private static async Task<IReadOnlyList<Document>> RunMixedLineageIngestAsync(byte[] outerZip, IsolatedParseWorkerClient client)
    {
        var formatOpts = Options.Create(new FormatRegistryOptions
        {
            DefaultMaxBytes = 52_428_800,
            ParseTimeoutSeconds = 30,
            MaxPages = 500,
            SniffHeadBytes = 512,
            Rules =
            [
                new FormatRuleOptions { Name = "zip", Extensions = [".zip"], MimeTypes = ["application/zip"], Enabled = true, ParserName = "ZipArchive" },
                new FormatRuleOptions { Name = "email", Extensions = [".eml"], MimeTypes = ["message/rfc822", "text/plain"], Enabled = true, ParserName = "Email" },
                new FormatRuleOptions { Name = "text", Extensions = [".txt"], MimeTypes = ["text/plain"], Enabled = true, ParserName = "PlainText" }
            ]
        });

        var formatRegistry = new ConfiguredFormatRegistry(formatOpts);
        var sniffer = new MagicByteContentSniffer(formatOpts, NullLogger<MagicByteContentSniffer>.Instance);
        var parserResolver = new DocumentParserResolver([new WorkerBackedDocumentParser(client), new PlainTextDocumentParser()], formatOpts);

        var docs = new List<Document>();
        var docRepo = new InMemDocRepo(docs);
        var ingest = new IngestDocumentService(
            new InMemBlobStore(),
            new InMemBlobRepo(),
            docRepo,
            sniffer,
            formatRegistry,
            parserResolver,
            new GenericDocumentClassifier(),
            new NoOpExtractor(),
            new NoOpReviewRepo(),
            new NoOpRevService(),
            new DocumentChunkIndexingService(
                new ChunkerRegistry([new StructureAwareChunker(new CharsPerTokenTokenCounter(Options.Create(new TokenCounterOptions())))]),
                new FakeEmbedder(),
                new NoOpProjWriter(),
                NullLogger<DocumentChunkIndexingService>.Instance),
            new FixedProfileProvider(),
            new NoOpProjWriter(),
            new NoOpPub(),
            client);

        var source = new IngestionSourceDescriptor("mix-src", KnowledgeSourceKind.Document, ".", "docs", ["group:eng"]);
        await ingest.IngestFileAsync(new IngestFileItem("outer.zip", "outer.zip", () => new MemoryStream(outerZip)), source);
        return docs;
    }

    private static byte[] BuildEmlWithZipAttachment(string zipName, byte[] zipBytes)
    {
        var b64 = Convert.ToBase64String(zipBytes);
        var raw =
            "From: a@example.com\r\n" +
            "To: b@example.com\r\n" +
            "Subject: Nested\r\n" +
            "MIME-Version: 1.0\r\n" +
            "Content-Type: multipart/mixed; boundary=\"bnd-mix\"\r\n\r\n" +
            "--bnd-mix\r\n" +
            "Content-Type: text/plain\r\n\r\n" +
            "Body\r\n" +
            "--bnd-mix\r\n" +
            $"Content-Type: application/zip; name=\"{zipName}\"\r\n" +
            "Content-Transfer-Encoding: base64\r\n" +
            $"Content-Disposition: attachment; filename=\"{zipName}\"\r\n\r\n" +
            $"{b64}\r\n" +
            "--bnd-mix--\r\n";
        return Encoding.UTF8.GetBytes(raw);
    }

    private sealed class InMemBlobStore : IBlobStore
    {
        private readonly Dictionary<string, byte[]> _b = new();
        public Task<BlobDescriptor> PutAsync(Stream content, CancellationToken ct = default)
        {
            using var ms = new MemoryStream();
            content.CopyTo(ms);
            var bytes = ms.ToArray();
            var h = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
            var ex = _b.ContainsKey(h);
            _b[h] = bytes;
            return Task.FromResult(new BlobDescriptor(BlobHash.Parse(h), ByteSize.From(bytes.LongLength), ex));
        }
        public Task<Stream> OpenReadAsync(BlobHash hash, CancellationToken ct = default) => Task.FromResult<Stream>(new MemoryStream(_b[hash.Value], false));
        public Task<bool> ExistsAsync(BlobHash hash, CancellationToken ct = default) => Task.FromResult(_b.ContainsKey(hash.Value));
        public Task DeleteAsync(BlobHash hash, CancellationToken ct = default) { _b.Remove(hash.Value); return Task.CompletedTask; }
    }

    private sealed class InMemDocRepo(List<Document> docs) : IDocumentRepository
    {
        public Task<Document?> GetAsync(Guid id, CancellationToken ct = default) => Task.FromResult(docs.FirstOrDefault(d => d.Id == id));
        public Task<Document?> GetBySourceAndExternalIdAsync(string s, string e, CancellationToken ct = default) => Task.FromResult(docs.FirstOrDefault(d => d.Source == s && d.ExternalId == e));
        public Task<IReadOnlyList<Document>> ListBySourceAsync(string s, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Document>>(docs.Where(d => d.Source == s).ToList());
        public Task<IReadOnlyList<Document>> ListByRevisionGroupAsync(Guid g, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Document>>([]);
        public Task<IReadOnlyList<Document>> ListChildrenAsync(Guid p, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Document>>(docs.Where(d => d.ParentDocumentId == p).ToList());
        public Task<IReadOnlyList<Document>> ListForReprocessAsync(string? s, bool o, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Document>>(docs);
        public Task<Document> ReloadFreshAsync(Document d, CancellationToken ct = default) => Task.FromResult(d);
        public void Add(Document d) => docs.Add(d);
        public void Remove(Document d) => docs.Remove(d);
    }

    private sealed class InMemBlobRepo : IStoredBlobRepository
    {
        private readonly Dictionary<string, StoredBlob> _b = new();
        public Task<StoredBlob?> GetAsync(BlobHash h, CancellationToken ct = default) => Task.FromResult(_b.GetValueOrDefault(h.Value));
        public Task<IReadOnlyList<StoredBlob>> ListUnreferencedAsync(int batchSize, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<StoredBlob>>([]);
        public void Add(StoredBlob b) => _b[b.Id.Value] = b;
        public void Remove(StoredBlob b) => _b.Remove(b.Id.Value);
    }

    private sealed class NoOpExtractor : IMetadataExtractor
    {
        public string ExtractorVersion => "1.0.0";
        public Task<ExtractionResult> ExtractAsync(ParsedDocument d, string t, string f, CancellationToken ct = default) => Task.FromResult(new ExtractionResult([], "1.0.0", false, []));
    }

    private sealed class NoOpReviewRepo : IReviewItemRepository
    {
        public Task<ReviewItem?> GetAsync(Guid id, CancellationToken ct = default) => Task.FromResult<ReviewItem?>(null);
        public Task<bool> ExistsPendingAsync(Guid d, string? f, string r, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> HasOtherPendingAsync(Guid d, Guid ex, CancellationToken ct = default) => Task.FromResult(false);
        public void Add(ReviewItem item) { }
    }

    private sealed class NoOpRevService : IRevisionGroupingService
    {
        public string? ComputeIdentityKey(string dt, IReadOnlyDictionary<string, string> m) => null;
        public string? ComputeIdentityKey(string dt, string? id) => null;
        public Task AcquireRevisionLocksAsync(Document d, string? k, CancellationToken ct = default) => Task.CompletedTask;
        public Task<bool> GroupAndSyncRevisionAsync(Document d, CancellationToken ct = default) => Task.FromResult(false);
        public Task RecomputeGroupAfterDeletionAsync(Guid g, Guid d, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeEmbedder : IBatchEmbeddingService
    {
        public Task<EmbeddingBatchResult> EmbedAsync(IReadOnlyList<string> texts, string p, CancellationToken ct = default) =>
            Task.FromResult(new EmbeddingBatchResult(texts.Select(_ => new float[4]).ToList(), 1));
    }

    private sealed class FixedProfileProvider : IIndexProfileProvider
    {
        private static readonly IndexProfileDescriptor P = new("docs", "fake", 4, "english", 400, 600, 50);
        public IndexProfileDescriptor Get(string name) => P;
    }

    private sealed class NoOpProjWriter : IRetrievalProjectionWriter
    {
        public Task ReplaceDocumentChunksAsync(Guid d, IReadOnlyList<ChunkProjectionInput> c, IReadOnlyCollection<string> p, string prof, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateDocumentAclAsync(Guid d, IReadOnlyCollection<string> p, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpdateRevisionStatusAsync(IReadOnlyCollection<Guid> ids, bool c, string? dt = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteDocumentChunksAsync(Guid d, CancellationToken ct = default) => Task.CompletedTask;
        public Task UpsertDocumentMetadataAsync(DocumentMetadataProjectionInput m, CancellationToken ct = default) => Task.CompletedTask;
        public Task DeleteDocumentMetadataAsync(Guid d, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class NoOpPub : IPublisher
    {
        public ValueTask Publish<TNotification>(TNotification n, CancellationToken ct = default) where TNotification : INotification => ValueTask.CompletedTask;
        public ValueTask Publish(object n, CancellationToken ct = default) => ValueTask.CompletedTask;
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

using System.Buffers.Binary;
using System.Security.Cryptography;
using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Extraction;
using Hemou.Application.Knowledge.Formats;
using Hemou.Application.Knowledge.Ocr;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Application.Knowledge.Revisions;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Chunking;
using Hemou.Domain.Knowledge.Classification;
using Hemou.Domain.Knowledge.Extraction;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Review;
using Hemou.Infrastructure.Knowledge.Chunking;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Ocr;
using Hemou.Infrastructure.Knowledge.Parsing;
using Hemou.SharedKernel;
using Mediator;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using UglyToad.PdfPig.Writer;

namespace Hemou.Infrastructure.Tests;

public sealed class OcrPipelineTests
{
    private static readonly FormatDefinition ImageFormat = new(
        "image-ocr",
        [".png", ".jpg", ".tiff"],
        ["image/png", "image/jpeg", "image/tiff"],
        true,
        null,
        "ImageOcr");

    private static readonly FormatDefinition PdfFormat = new(
        "pdf",
        [".pdf"],
        ["application/pdf"],
        true,
        null,
        "PdfPig");

    [Fact]
    public async Task ImageOcrParser_WhenOcrDisabled_ReturnsNeedsOcr_WhenEnabled_ReturnsParsed()
    {
        var pngBytes = BuildTinyPng(100, 100);
        var fakeOcr = new FakeOcrService { IsEnabled = false };
        var opts = Options.Create(new OcrOptions { Enabled = false, MaxPixels = 25_000_000 });
        var parser = new ImageOcrParser(fakeOcr, opts);

        await using (var s1 = new MemoryStream(pngBytes))
        {
            var r1 = await parser.ParseAsync(s1, new ParseRequest("scan.png", ImageFormat));
            Assert.Equal(ParseStatus.NeedsOcr, r1.Status);
        }

        fakeOcr.IsEnabled = true;
        fakeOcr.TextToReturn = "PUMP P-101 SERIAL 42";

        await using (var s2 = new MemoryStream(pngBytes))
        {
            var r2 = await parser.ParseAsync(s2, new ParseRequest("scan.png", ImageFormat));
            Assert.Equal(ParseStatus.Parsed, r2.Status);
            Assert.Contains(r2.Document!.Blocks, b => b.Text.Contains("PUMP P-101 SERIAL 42"));
        }
    }

    [Fact]
    public async Task ImageOcrParser_ExceedingMaxPixels_ReturnsFailed()
    {
        var pngBytes = BuildTinyPng(5000, 5000); // 25,000,000 pixels
        var fakeOcr = new FakeOcrService { IsEnabled = true };
        var opts = Options.Create(new OcrOptions { Enabled = true, MaxPixels = 1_000_000 });
        var parser = new ImageOcrParser(fakeOcr, opts);

        await using var stream = new MemoryStream(pngBytes);
        var res = await parser.ParseAsync(stream, new ParseRequest("huge.png", ImageFormat));

        Assert.Equal(ParseStatus.Failed, res.Status);
        Assert.Contains("MaxPixels", res.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PdfOcrFallback_TransitionsBlankPdfFromNeedsOcrToParsedWhenEnabled()
    {
        var blankPdf = BuildBlankPdf();
        var fakeOcr = new FakeOcrService { IsEnabled = false };
        var ocrOpts = Options.Create(new OcrOptions { Enabled = false, MaxPages = 10 });
        var fallback = new PdfOcrFallback(fakeOcr, ocrOpts);
        var pdfParser = new PdfPigDocumentParser(
            Options.Create(new ParsingOptions()),
            Options.Create(new FormatRegistryOptions { MaxPages = 100 }),
            fallback);

        await using (var s1 = new MemoryStream(blankPdf))
        {
            var r1 = await pdfParser.ParseAsync(s1, new ParseRequest("scanned.pdf", PdfFormat));
            Assert.Equal(ParseStatus.NeedsOcr, r1.Status);
        }

        fakeOcr.IsEnabled = true;
        fakeOcr.TextToReturn = "Scanned drawing title block";

        await using (var s2 = new MemoryStream(blankPdf))
        {
            var r2 = await pdfParser.ParseAsync(s2, new ParseRequest("scanned.pdf", PdfFormat));
            Assert.Equal(ParseStatus.Parsed, r2.Status);
            Assert.Contains(r2.Document!.Blocks, b => b.Text.Contains("Scanned drawing title block"));
        }
    }

    [Fact]
    public async Task NeedsOcrDocument_WhenOcrEnabledAndReprocessed_TransitionsToIndexed()
    {
        var pngBytes = BuildTinyPng(100, 100);
        var fakeOcr = new FakeOcrService { IsEnabled = false };
        var ocrOpts = Options.Create(new OcrOptions { Enabled = true, MaxPixels = 25_000_000 });
        var imageParser = new ImageOcrParser(fakeOcr, ocrOpts);

        var formatOpts = Options.Create(new FormatRegistryOptions
        {
            DefaultMaxBytes = 10_000_000,
            ParseTimeoutSeconds = 30,
            MaxPages = 100,
            SniffHeadBytes = 512,
            Rules =
            [
                new FormatRuleOptions
                {
                    Name = "image-ocr",
                    Extensions = [".png"],
                    MimeTypes = ["image/png"],
                    Enabled = true,
                    ParserName = "ImageOcr"
                }
            ]
        });

        var formatRegistry = new ConfiguredFormatRegistry(formatOpts);
        var sniffer = new MagicByteContentSniffer(formatOpts, NullLogger<MagicByteContentSniffer>.Instance);
        var parserResolver = new DocumentParserResolver([imageParser], formatOpts);

        var blobStore = new InMemoryBlobStore();
        var docRepo = new InMemoryDocumentRepository();
        var blobRepo = new InMemoryStoredBlobRepository();
        var jobRepo = new InMemoryIngestionJobRepository();
        var source = new IngestionSourceDescriptor(
            "docs-dev",
            KnowledgeSourceKind.Document,
            ".",
            "docs",
            ["group:eng"]);

        var projectionWriter = new NoOpProjectionWriter();
        var ingestService = new IngestDocumentService(
            blobStore,
            blobRepo,
            docRepo,
            sniffer,
            formatRegistry,
            parserResolver,
            new GenericDocumentClassifier(),
            new NoOpMetadataExtractor(),
            new InMemoryReviewItemRepository(),
            new NoOpRevisionGroupingService(),
            new DocumentChunkIndexingService(
                new ChunkerRegistry([new StructureAwareChunker(new CharsPerTokenTokenCounter(Options.Create(new TokenCounterOptions())))]),
                new FakeBatchEmbeddingService(),
                projectionWriter,
                NullLogger<DocumentChunkIndexingService>.Instance),
            new SingleProfileProvider(),
            projectionWriter,
            new NoOpPublisher());

        // 1. Ingest with OCR disabled -> NeedsOcr
        var item = new IngestFileItem("scan.png", "scan.png", () => new MemoryStream(pngBytes));
        await ingestService.IngestFileAsync(item, source);
        var doc = Assert.Single(docRepo.Docs);
        Assert.Equal(DocumentStatus.NeedsOcr, doc.Status);

        // 2. Enable OCR and run ReprocessDocumentsHandler -> queues job
        fakeOcr.IsEnabled = true;
        fakeOcr.TextToReturn = "Pump Tag P-777";
        var wakeup = new NoOpWakeupSignal();
        var reprocessHandler = new ReprocessDocumentsHandler(
            docRepo,
            jobRepo,
            new SingleSourceRegistry(source),
            formatRegistry,
            parserResolver,
            new GenericDocumentClassifier(),
            new NoOpMetadataExtractor(),
            new NoOpUnitOfWork(),
            wakeup);

        var reprocessResult = await reprocessHandler.Handle(new ReprocessDocumentsCommand("docs-dev", OnlyOutdated: true), CancellationToken.None);
        Assert.True(reprocessResult.IsSuccess);
        Assert.Single(reprocessResult.Value);

        // 3. Reprocess from stored blob -> Indexed
        await ingestService.ReprocessFromBlobAsync(doc, source);
        Assert.Equal(DocumentStatus.Indexed, doc.Status);
    }

    [Fact]
    public void OcrOptionsValidator_ValidatesRequiredFieldsWhenEnabled()
    {
        var validator = new OcrOptionsValidator();
        Assert.True(validator.Validate(null, new OcrOptions { Enabled = false }).Succeeded);
        Assert.True(validator.Validate(null, new OcrOptions { Enabled = true, Endpoint = "not-a-uri" }).Failed);
        Assert.True(validator.Validate(null, new OcrOptions { Enabled = true, Endpoint = "http://localhost:8884", Languages = ["eng"] }).Succeeded);
    }

    [Fact]
    public async Task ImageOcrParser_OversizedTiff_AndUnknownDimensions_FailClosed()
    {
        var tiffBytes = BuildTinyTiffLittleEndian(5000, 5000); // 25,000,000 pixels
        var fakeOcr = new FakeOcrService { IsEnabled = true };
        var parser = new ImageOcrParser(fakeOcr, Options.Create(new OcrOptions { Enabled = true, MaxPixels = 1_000_000 }));

        await using (var s1 = new MemoryStream(tiffBytes))
        {
            var res = await parser.ParseAsync(s1, new ParseRequest("big.tiff", ImageFormat));
            Assert.Equal(ParseStatus.Failed, res.Status);
            Assert.Contains("MaxPixels", res.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        }

        await using (var s2 = new MemoryStream([0x01, 0x02, 0x03, 0x04]))
        {
            var res = await parser.ParseAsync(s2, new ParseRequest("corrupt.png", ImageFormat));
            Assert.Equal(ParseStatus.Failed, res.Status);
            Assert.Contains("dimensions", res.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        }

        // Multi-IFD TIFF: IFD0 is 10x10 (allowed), IFD1 is 5000x5000 (exceeds MaxPixels) -> rejected
        var multiIfdTiff = BuildTwoIfdTiffLittleEndian(10, 10, 5000, 5000);
        await using (var s3 = new MemoryStream(multiIfdTiff))
        {
            var res = await parser.ParseAsync(s3, new ParseRequest("multi-page.tiff", ImageFormat));
            Assert.Equal(ParseStatus.Failed, res.Status);
            Assert.Contains("MaxPixels", res.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        }

        // TIFF with MaxPages + 1 IFDs -> fails closed rather than silently accepting unvalidated IFDs
        var threeIfdTiff = BuildMultiIfdTiffLittleEndian(3, 10, 10);
        var strictPageParser = new ImageOcrParser(fakeOcr, Options.Create(new OcrOptions { Enabled = true, MaxPixels = 1_000_000, MaxPages = 2 }));
        await using (var s4 = new MemoryStream(threeIfdTiff))
        {
            var res = await strictPageParser.ParseAsync(s4, new ParseRequest("too-many-pages.tiff", ImageFormat));
            Assert.Equal(ParseStatus.Failed, res.Status);
            Assert.Contains("dimensions", res.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task HttpOcrService_StartupDisabled_LiveSnapshotEnabled_ExecutesRecognition()
    {
        var handler = new FakeOcrHttpHandler();
        using var httpClient = new HttpClient(handler);
        var snapshot = new StaticSnapshotProvider(new Hemou.Application.Admin.AdminSettingsDto(
            OcrEnabled: true,
            OcrLanguages: ["eng", "deu"],
            MaxUploadBytes: 50_000_000,
            WorkerTimeoutSeconds: 60,
            WorkerMemoryMb: 512,
            RetrievalCacheEnabled: false,
            RetrievalCacheTtlSeconds: 60));

        using var service = new HttpOcrService(
            httpClient,
            Options.Create(new OcrOptions { Enabled = false, Endpoint = "http://127.0.0.1:8884", Languages = ["eng"] }),
            snapshot);

        Assert.True(service.IsEnabled);
        await using var stream = new MemoryStream(BuildTinyPng(10, 10));
        var res = await service.RecognizeAsync(stream, new OcrRequest("scan.png", "image/png"));
        Assert.True(res.Succeeded);
        Assert.Equal("Live OCR text", res.Pages[0].Text);
        Assert.True(handler.Called);
    }

    private static byte[] BuildTinyTiffLittleEndian(ushort width, ushort height)
    {
        var buf = new byte[40];
        buf[0] = 0x49; buf[1] = 0x49; // II
        buf[2] = 0x2A; buf[3] = 0x00; // 42
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), 8); // IFD offset = 8
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(8, 2), 2); // 2 entries
        // Entry 0: ImageWidth (0x0100), SHORT (3), count 1, value width
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(10, 2), 0x0100);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(12, 2), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(14, 4), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(18, 2), width);
        // Entry 1: ImageLength (0x0101), SHORT (3), count 1, value height
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(22, 2), 0x0101);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(24, 2), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(26, 4), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(30, 2), height);
        return buf;
    }

    private static byte[] BuildTwoIfdTiffLittleEndian(ushort w0, ushort h0, ushort w1, ushort h1)
    {
        // Header (8) + IFD0 (2 + 24 + 4 = 30 -> offset 38) + IFD1 (2 + 24 + 4 = 30 -> offset 68)
        var buf = new byte[72];
        buf[0] = 0x49; buf[1] = 0x49;
        buf[2] = 0x2A; buf[3] = 0x00;
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), 8);

        // IFD0 at 8
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(8, 2), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(10, 2), 0x0100);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(12, 2), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(14, 4), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(18, 2), w0);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(22, 2), 0x0101);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(24, 2), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(26, 4), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(30, 2), h0);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(34, 4), 38); // next IFD offset = 38

        // IFD1 at 38
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(38, 2), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(40, 2), 0x0100);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(42, 2), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(44, 4), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(48, 2), w1);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(52, 2), 0x0101);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(54, 2), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(56, 4), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(60, 2), h1);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(64, 4), 0); // end of IFDs
        return buf;
    }

    private static byte[] BuildMultiIfdTiffLittleEndian(int ifdCount, ushort width, ushort height)
    {
        const int ifdSize = 30;
        var buf = new byte[8 + (ifdCount * ifdSize)];
        buf[0] = 0x49; buf[1] = 0x49;
        buf[2] = 0x2A; buf[3] = 0x00;
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), 8);

        for (var idx = 0; idx < ifdCount; idx++)
        {
            var pos = 8 + (idx * ifdSize);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(pos, 2), 2);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(pos + 2, 2), 0x0100);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(pos + 4, 2), 3);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(pos + 6, 4), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(pos + 10, 2), width);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(pos + 14, 2), 0x0101);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(pos + 16, 2), 3);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(pos + 18, 4), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(buf.AsSpan(pos + 22, 2), height);
            var nextOffset = idx + 1 < ifdCount ? (uint)(pos + ifdSize) : 0u;
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(pos + 26, 4), nextOffset);
        }

        return buf;
    }

    private sealed class StaticSnapshotProvider(Hemou.Application.Admin.AdminSettingsDto settings)
        : Hemou.Application.Admin.IAdminConfigurationSnapshotProvider
    {
        public Hemou.Application.Admin.AdminConfigurationSnapshot Current { get; } = new(1, [], [], [], [], settings);
        public Task RefreshAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeOcrHttpHandler : HttpMessageHandler
    {
        public bool Called { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Called = true;
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"text":"Live OCR text"}""", System.Text.Encoding.UTF8, "application/json")
            });
        }
    }

    private static byte[] BuildTinyPng(uint width, uint height)
    {
        var bytes = new byte[32];
        bytes[0] = 0x89;
        bytes[1] = 0x50;
        bytes[2] = 0x4E;
        bytes[3] = 0x47;
        bytes[4] = 0x0D;
        bytes[5] = 0x0A;
        bytes[6] = 0x1A;
        bytes[7] = 0x0A;
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16, 4), width);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20, 4), height);
        return bytes;
    }

    private static byte[] BuildBlankPdf()
    {
        var builder = new PdfDocumentBuilder();
        builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
        return builder.Build();
    }

    private sealed class FakeOcrService : IOcrService
    {
        public bool IsEnabled { get; set; }
        public string TextToReturn { get; set; } = string.Empty;

        public Task<OcrResult> RecognizeAsync(Stream content, OcrRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(IsEnabled
                ? OcrResult.Success([new OcrPageText(1, TextToReturn)])
                : OcrResult.Disabled());
    }

    private sealed class InMemoryBlobStore : IBlobStore
    {
        private readonly Dictionary<string, byte[]> _blobs = new();

        public Task<BlobDescriptor> PutAsync(Stream content, CancellationToken cancellationToken = default)
        {
            using var ms = new MemoryStream();
            content.CopyTo(ms);
            var bytes = ms.ToArray();
            var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            var existed = _blobs.ContainsKey(hash);
            _blobs[hash] = bytes;
            return Task.FromResult(new BlobDescriptor(BlobHash.Parse(hash), ByteSize.From(bytes.LongLength), existed));
        }

        public Task<Stream> OpenReadAsync(BlobHash hash, CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream>(new MemoryStream(_blobs[hash.Value], writable: false));

        public Task<bool> ExistsAsync(BlobHash hash, CancellationToken cancellationToken = default) =>
            Task.FromResult(_blobs.ContainsKey(hash.Value));

        public Task DeleteAsync(BlobHash hash, CancellationToken cancellationToken = default)
        {
            _blobs.Remove(hash.Value);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryDocumentRepository : IDocumentRepository
    {
        public List<Document> Docs { get; } = [];
        public Task<Document?> GetAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(Docs.FirstOrDefault(d => d.Id == id));
        public Task<Document?> GetBySourceAndExternalIdAsync(string source, string externalId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Docs.FirstOrDefault(d => d.Source == source && d.ExternalId == externalId));
        public Task<IReadOnlyList<Document>> ListBySourceAsync(string source, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Document>>(Docs.Where(d => d.Source == source).ToList());
        public Task<IReadOnlyList<Document>> ListByRevisionGroupAsync(Guid revisionGroupId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Document>>(Docs.Where(d => d.RevisionGroupId == revisionGroupId).ToList());
        public Task<IReadOnlyList<Document>> ListChildrenAsync(Guid parentDocumentId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Document>>(Docs.Where(d => d.ParentDocumentId == parentDocumentId && d.Status != DocumentStatus.Deleted).ToList());
        public Task<IReadOnlyList<Document>> ListForReprocessAsync(string? source, bool onlyOutdated, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Document>>(Docs.Where(d => source is null || d.Source == source).ToList());
        public Task<Document> ReloadFreshAsync(Document document, CancellationToken cancellationToken = default) => Task.FromResult(document);
        public void Add(Document document) => Docs.Add(document);
        public void Remove(Document document) => Docs.Remove(document);
    }

    private sealed class InMemoryStoredBlobRepository : IStoredBlobRepository
    {
        private readonly Dictionary<string, StoredBlob> _blobs = new();
        public Task<StoredBlob?> GetAsync(BlobHash hash, CancellationToken cancellationToken = default) =>
            Task.FromResult(_blobs.GetValueOrDefault(hash.Value));
        public Task<IReadOnlyList<StoredBlob>> ListUnreferencedAsync(int batchSize, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StoredBlob>>([]);
        public void Add(StoredBlob blob) => _blobs[blob.Id.Value] = blob;
        public void Remove(StoredBlob blob) => _blobs.Remove(blob.Id.Value);
    }

    private sealed class InMemoryIngestionJobRepository : IIngestionJobRepository
    {
        private readonly List<IngestionJob> _jobs = [];
        public Task<IngestionJob?> GetAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult(_jobs.FirstOrDefault(j => j.Id == id));
        public Task<bool> HasActiveJobForSourceAsync(string source, CancellationToken cancellationToken = default) =>
            Task.FromResult(_jobs.Any(j => j.Source == source && j.Status is IngestionJobStatus.Queued or IngestionJobStatus.Running));
        public Task<IngestionJob?> TryClaimNextAsync(string workerId, TimeSpan staleTimeout, CancellationToken cancellationToken = default) => Task.FromResult<IngestionJob?>(null);
        public Task<bool> TryRenewLeaseAsync(Guid jobId, Guid leaseToken, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> VerifyLeaseInTransactionAsync(Guid jobId, Guid leaseToken, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> TryUpdateProgressAsync(Guid jobId, Guid leaseToken, int discoveredDelta, int processedDelta, int skippedDelta, int failedDelta, int deletedDelta, int embeddingCallsDelta, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> TryCompleteAsync(Guid jobId, Guid leaseToken, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<bool> TryFailAsync(Guid jobId, Guid leaseToken, string safeMessage, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) => Task.FromResult(true);
        public void Add(IngestionJob job) => _jobs.Add(job);
    }

    private sealed class NoOpMetadataExtractor : IMetadataExtractor
    {
        public string ExtractorVersion => "1.0.0";
        public Task<ExtractionResult> ExtractAsync(ParsedDocument document, string documentType, string fileName, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ExtractionResult([], ExtractorVersion, false, []));
    }

    private sealed class InMemoryReviewItemRepository : IReviewItemRepository
    {
        public Task<ReviewItem?> GetAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult<ReviewItem?>(null);
        public Task<bool> ExistsPendingAsync(Guid documentId, string? fieldName, string reason, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<bool> HasOtherPendingAsync(Guid documentId, Guid excludeReviewItemId, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public void Add(ReviewItem item) { }
    }

    private sealed class NoOpRevisionGroupingService : IRevisionGroupingService
    {
        public string? ComputeIdentityKey(string documentType, IReadOnlyDictionary<string, string> metadata) => null;
        public string? ComputeIdentityKey(string documentType, string? identifier) => null;
        public Task AcquireRevisionLocksAsync(Document document, string? candidateIdentityKey, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> GroupAndSyncRevisionAsync(Document document, CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task RecomputeGroupAfterDeletionAsync(Guid groupId, Guid deletedDocumentId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeBatchEmbeddingService : IBatchEmbeddingService
    {
        public Task<EmbeddingBatchResult> EmbedAsync(IReadOnlyList<string> texts, string profileName, CancellationToken cancellationToken = default)
        {
            var vectors = texts.Select(_ => new float[4]).ToList();
            return Task.FromResult(new EmbeddingBatchResult(vectors, 1));
        }
    }

    private sealed class SingleProfileProvider : IIndexProfileProvider
    {
        private static readonly IndexProfileDescriptor Profile = new("docs", "fake-embed", 4, "english", 400, 600, 50);
        public IndexProfileDescriptor Get(string name) => Profile;
        public IReadOnlyList<IndexProfileDescriptor> ListAll() => [Profile];
    }

    private sealed class NoOpProjectionWriter : IRetrievalProjectionWriter
    {
        public Task ReplaceDocumentChunksAsync(Guid documentId, IReadOnlyList<ChunkProjectionInput> chunks, IReadOnlyCollection<string> allowedPrincipals, string profileName, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateDocumentAclAsync(Guid documentId, IReadOnlyCollection<string> allowedPrincipals, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateRevisionStatusAsync(IReadOnlyCollection<Guid> documentIds, bool isCurrentRevision, string? documentType = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeleteDocumentChunksAsync(Guid documentId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpsertDocumentMetadataAsync(DocumentMetadataProjectionInput metadata, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeleteDocumentMetadataAsync(Guid documentId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class NoOpPublisher : IPublisher
    {
        public ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default) where TNotification : INotification => ValueTask.CompletedTask;
        public ValueTask Publish(object notification, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class SingleSourceRegistry(IngestionSourceDescriptor source) : IIngestionSourceRegistry
    {
        public IngestionSourceDescriptor? Get(string sourceName) => sourceName == source.Name ? source : null;
        public IReadOnlyList<IngestionSourceDescriptor> List() => [source];
    }

    private sealed class NoOpUnitOfWork : IUnitOfWork
    {
        public Task BeginAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public IReadOnlyCollection<IDomainEvent> CollectAndClearDomainEvents() => [];
    }

    private sealed class NoOpWakeupSignal : IIngestionWakeupSignal
    {
        public void Signal() { }
    }
}

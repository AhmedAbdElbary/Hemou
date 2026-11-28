using Hemou.Application.Common;
using Hemou.Application.Evaluation.Contracts;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Extraction;
using Hemou.Application.Knowledge.Formats;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Application.Knowledge.Revisions;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Chunking;
using Hemou.Domain.Knowledge.Review;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hemou.Infrastructure.Knowledge.Evaluation;

public sealed class KnowledgeEvalReingestProbe(
    IServiceScopeFactory? scopeFactory = null,
    Func<IDocumentRepository, IDocumentRepository>? repositoryDecorator = null) : IEvalReingestProbe
{
    private const string ProbeFilePath = "eval/fixtures/m2-sample-spec.pdf";

    public async Task<int?> MeasureUnchangedReingestEmbeddingCallsAsync(CancellationToken cancellationToken = default)
    {
        if (scopeFactory is null)
            return null;

        var fullPath = ResolveRepoRelativePath(ProbeFilePath);
        var fileInfo = new FileInfo(fullPath);
        var source = new IngestionSourceDescriptor(
            $"eval-reingest-probe-{Guid.NewGuid():N}",
            KnowledgeSourceKind.Document,
            Path.GetDirectoryName(fullPath) ?? ".",
            "docs",
            ["role:Admin"]);

        var item = new IngestFileItem(
            "m2-sample-spec.pdf",
            fileInfo.Name,
            () => File.OpenRead(fullPath));

        // Pass 1: initial ingest & embed in isolated scope
        var pass1Calls = await RunIngestPassAsync(item, source, applyDecorator: false, cancellationToken);
        if (pass1Calls is null)
            return null;

        // Pass 2: unchanged re-ingest in fresh scope (reloads persisted document from Postgres)
        return await RunIngestPassAsync(item, source, applyDecorator: true, cancellationToken);
    }

    private async Task<int?> RunIngestPassAsync(
        IngestFileItem item,
        IngestionSourceDescriptor source,
        bool applyDecorator,
        CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory!.CreateAsyncScope();
        var sp = scope.ServiceProvider;

        var blobStore = sp.GetService<IBlobStore>();
        var storedBlobRepo = sp.GetService<IStoredBlobRepository>();
        var docRepo = sp.GetService<IDocumentRepository>();
        var sniffer = sp.GetService<IContentSniffer>();
        var formatRegistry = sp.GetService<IFormatRegistry>();
        var parserResolver = sp.GetService<IDocumentParserResolver>();
        var classifier = sp.GetService<IDocumentClassifier>();
        var metadataExtractor = sp.GetService<IMetadataExtractor>();
        var reviewRepo = sp.GetService<IReviewItemRepository>();
        var revisionService = sp.GetService<IRevisionGroupingService>();
        var chunkerRegistry = sp.GetService<IChunkerRegistry>();
        var batchEmbedder = sp.GetService<IBatchEmbeddingService>();
        var indexProfileProvider = sp.GetService<IIndexProfileProvider>();
        var projectionWriter = sp.GetService<IRetrievalProjectionWriter>();
        var publisher = sp.GetService<IPublisher>();
        var uow = sp.GetService<IUnitOfWork>();
        var chunkLogger = sp.GetService<ILogger<DocumentChunkIndexingService>>();

        if (blobStore is null || storedBlobRepo is null || docRepo is null || sniffer is null ||
            formatRegistry is null || parserResolver is null || classifier is null || metadataExtractor is null ||
            reviewRepo is null || revisionService is null || chunkerRegistry is null || batchEmbedder is null ||
            indexProfileProvider is null || projectionWriter is null || publisher is null || uow is null || chunkLogger is null)
        {
            return null;
        }

        if (applyDecorator && repositoryDecorator is not null)
            docRepo = repositoryDecorator(docRepo);

        var countingEmbedder = new CountingBatchEmbeddingService(batchEmbedder);
        var chunkIndexingService = new DocumentChunkIndexingService(
            chunkerRegistry,
            countingEmbedder,
            projectionWriter,
            chunkLogger);

        var ingestService = new IngestDocumentService(
            blobStore,
            storedBlobRepo,
            docRepo,
            sniffer,
            formatRegistry,
            parserResolver,
            classifier,
            metadataExtractor,
            reviewRepo,
            revisionService,
            chunkIndexingService,
            indexProfileProvider,
            projectionWriter,
            publisher);

        await uow.BeginAsync(cancellationToken);
        try
        {
            await ingestService.IngestFileAsync(item, source, cancellationToken);
            await uow.SaveChangesAsync(cancellationToken);
            await uow.CommitAsync(cancellationToken);
        }
        catch
        {
            await uow.RollbackAsync(CancellationToken.None);
            throw;
        }

        return countingEmbedder.CallCount;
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

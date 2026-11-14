using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Chunking;
using Hemou.Domain.Knowledge.Parsing;
using Microsoft.Extensions.Logging;

namespace Hemou.Application.Knowledge;

public sealed class DocumentChunkIndexingService(
    IChunkerRegistry chunkerRegistry,
    IBatchEmbeddingService batchEmbeddingService,
    IRetrievalProjectionWriter projectionWriter,
    ILogger<DocumentChunkIndexingService> logger)
{
    public async Task<(bool Succeeded, int EmbeddingCallCount, IReadOnlyList<ChunkProjectionInput> Projections)> PrepareChunkProjectionsAsync(
        Guid documentId,
        string documentType,
        bool isCurrentRevision,
        string title,
        IReadOnlyDictionary<string, string> metadata,
        ParsedDocument parsedDoc,
        IndexProfileDescriptor profile,
        CancellationToken cancellationToken = default)
    {
        var chunker = chunkerRegistry.Resolve(documentType);
        var budget = new ChunkingBudget(profile.TargetTokens, profile.MaxTokens, profile.OverlapTokens);
        var drafts = chunker.Chunk(parsedDoc, budget, title, metadata);

        if (drafts.Count == 0)
            return (true, 0, []);

        EmbeddingBatchResult embedResult;
        try
        {
            embedResult = await batchEmbeddingService.EmbedAsync(
                drafts.Select(d => d.EmbeddingText).ToArray(),
                profile.Name,
                cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Embedding generation failed for document {DocumentId}", documentId);
            return (false, 0, []);
        }

        var projectionInputs = new List<ChunkProjectionInput>(drafts.Count);
        for (var i = 0; i < drafts.Count; i++)
        {
            var draft = drafts[i];
            projectionInputs.Add(new ChunkProjectionInput(
                draft.Ordinal,
                draft.Content,
                embedResult.Vectors[i],
                draft.TokenCount,
                new ChunkLocatorDto(
                    draft.PageNumber,
                    draft.StartLine,
                    draft.EndLine,
                    draft.SectionPath,
                    draft.CharOffset,
                    draft.Length,
                    draft.BboxLeft,
                    draft.BboxBottom,
                    draft.BboxRight,
                    draft.BboxTop),
                documentType,
                isCurrentRevision));
        }

        return (true, embedResult.CallCount, projectionInputs);
    }

    public async Task<(bool Succeeded, int EmbeddingCallCount, int ChunkCount)> ChunkEmbedAndProjectAsync(
        Document doc,
        ParsedDocument parsedDoc,
        IndexProfileDescriptor profile,
        IReadOnlyCollection<string> aclStrings,
        CancellationToken cancellationToken = default)
    {
        var (succeeded, callCount, projectionInputs) = await PrepareChunkProjectionsAsync(
            doc.Id,
            doc.DocumentType,
            doc.IsCurrentRevision,
            doc.Title,
            doc.Metadata,
            parsedDoc,
            profile,
            cancellationToken);

        if (!succeeded || projectionInputs.Count == 0)
        {
            await projectionWriter.DeleteDocumentChunksAsync(doc.Id, cancellationToken);
            return (succeeded, callCount, 0);
        }

        await projectionWriter.ReplaceDocumentChunksAsync(
            doc.Id,
            projectionInputs,
            aclStrings,
            profile.Name,
            cancellationToken);

        return (true, callCount, projectionInputs.Count);
    }
}

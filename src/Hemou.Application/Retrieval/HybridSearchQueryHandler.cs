using Hemou.Application.Admin;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Retrieval;
using Mediator;
using Microsoft.Extensions.Logging;

namespace Hemou.Application.Retrieval;

public sealed class HybridSearchQueryHandler(
    IQueryRouter queryRouter,
    IBatchEmbeddingService embeddingService,
    IHybridSearchReadStore readStore,
    IRetrievalSettingsProvider settingsProvider,
    RrfFusionRanker ranker,
    IReranker reranker,
    IRetrievalCache? retrievalCache = null,
    IIndexProfileProvider? profileProvider = null,
    ILogger<HybridSearchQueryHandler>? logger = null,
    IAdminConfigurationSnapshotProvider? snapshotProvider = null)
    : IQueryHandler<HybridSearchQuery, HybridSearchResult>
{
    public async ValueTask<HybridSearchResult> Handle(
        HybridSearchQuery query,
        CancellationToken cancellationToken)
    {
        if (query.CallerPrincipals.Count == 0 || string.IsNullOrWhiteSpace(query.Query))
            return new HybridSearchResult([], UsedExactFallback: false, Reranked: false, RerankerTimedOut: false);

        var filter = query.Filter is null
            ? RetrievalFilter.Default
            : new RetrievalFilter(
                query.Filter.DocumentType,
                query.Filter.Source,
                query.Filter.IncludeSuperseded,
                query.Filter.MetadataPredicates);

        var plan = queryRouter.Route(query.Query, filter);
        var targetProfile = string.IsNullOrWhiteSpace(query.IndexProfile)
            ? plan.TargetProfile
            : query.IndexProfile.Trim();
        var settings = settingsProvider.GetForProfile(targetProfile);
        var profile = profileProvider?.Get(targetProfile);
        var embeddingModel = profile?.EmbeddingModel ?? "default";
        var indexVersion = $"{profile?.EmbeddingDimensions ?? 0}:{snapshotProvider?.Current.Version ?? 0}";
        var filterKey = $"{filter.DocumentType}|{filter.Source}|{filter.IncludeSuperseded}|{query.TopK}";

        if (retrievalCache is not null &&
            retrievalCache.TryGet(query.Query, query.CallerPrincipals, filterKey, targetProfile, embeddingModel, indexVersion, out var cached) &&
            cached is not null)
        {
            return cached;
        }

        var startEpoch = retrievalCache?.CurrentEpoch ?? 0;

        float[] queryEmbedding = [];
        try
        {
            var embedResult = await embeddingService.EmbedAsync(
                [query.Query],
                targetProfile,
                cancellationToken);
            if (embedResult.Vectors.Count > 0)
                queryEmbedding = embedResult.Vectors[0];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Embedding provider unavailable; degrading to authorized keyword-only FTS retrieval.");
            queryEmbedding = [];
        }

        var batch = await readStore.SearchCandidatesAsync(
            new HybridReadStoreRequest(
                query.Query,
                queryEmbedding,
                targetProfile,
                query.CallerPrincipals,
                plan.Filter,
                settings.CandidateLimit),
            cancellationToken);

        var effectiveTopK = query.TopK.HasValue && query.TopK.Value > 0
            ? query.TopK.Value
            : settings.FinalTopK;

        var fused = ranker.Fuse(
            batch.VectorCandidates,
            batch.FtsCandidates,
            queryEmbedding.Length == 0 ? 0.0 : settings.VectorWeight,
            settings.FtsWeight,
            settings.RrfK,
            topK: null);

        var rerankOutcome = await reranker.RerankAsync(
            query.Query,
            fused,
            effectiveTopK,
            cancellationToken);

        var hits = rerankOutcome.Candidates.Select(MapToHit).ToArray();
        var result = new HybridSearchResult(
            hits,
            batch.UsedExactFallback,
            rerankOutcome.Reranked,
            rerankOutcome.TimedOut);

        if (queryEmbedding.Length > 0)
            retrievalCache?.TrySet(query.Query, query.CallerPrincipals, filterKey, targetProfile, embeddingModel, indexVersion, startEpoch, result);

        return result;
    }

    private static HybridSearchHitDto MapToHit(RetrievalCandidate candidate) =>
        new(
            candidate.ChunkId,
            candidate.DocumentId,
            candidate.Ordinal,
            candidate.Content,
            new ChunkLocatorDto(
                candidate.Locator.PageNumber,
                candidate.Locator.StartLine,
                candidate.Locator.EndLine,
                candidate.Locator.SectionPath,
                candidate.Locator.CharOffset,
                candidate.Locator.Length,
                candidate.Locator.BboxLeft,
                candidate.Locator.BboxBottom,
                candidate.Locator.BboxRight,
                candidate.Locator.BboxTop),
            candidate.Title,
            candidate.DocumentType,
            candidate.RevisionLabel,
            candidate.IsCurrentRevision,
            candidate.Source,
            candidate.VectorScore,
            candidate.FtsScore,
            candidate.RrfScore,
            candidate.RerankerScore,
            candidate.CodeLocator is null
                ? null
                : new CodeChunkLocatorDto(
                    candidate.CodeLocator.Repo,
                    candidate.CodeLocator.Path,
                    candidate.CodeLocator.CommitSha,
                    candidate.CodeLocator.StartLine,
                    candidate.CodeLocator.EndLine,
                    candidate.CodeLocator.SymbolName));
}

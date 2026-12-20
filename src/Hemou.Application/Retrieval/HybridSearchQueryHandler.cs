using System.Runtime.ExceptionServices;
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
    ILogger<HybridSearchQueryHandler>? logger = null,
    IGraphRagExpander? graphRagExpander = null,
    IRetrievalCache? retrievalCache = null,
    IIndexProfileProvider? profileProvider = null,
    IAdminConfigurationSnapshotProvider? snapshotProvider = null)
    : IQueryHandler<HybridSearchQuery, HybridSearchResult>
{
    private const string DefaultProfile = "docs";
    private const int CrossProfileRrfK = 60;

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

        IReadOnlyCollection<string>? scopeOverride = query.ScopeOverride is { Count: > 0 }
            ? query.ScopeOverride
            : string.IsNullOrWhiteSpace(query.IndexProfile) ? null : [query.IndexProfile.Trim()];

        var plan = await queryRouter.RouteAsync(query.Query, filter, scopeOverride, cancellationToken);

        // Structured plans are executed by the structured metadata path; hybrid evidence keeps the caller's filter.
        var searchFilter = plan.UseStructuredQuery ? filter : plan.TypedFilters;
        var targetProfiles = plan.TargetProfiles.Count > 0 ? plan.TargetProfiles : [DefaultProfile];

        var isGraphImpactQuery = plan.Reason == RoutingReason.ImpactIntent && graphRagExpander is { Enabled: true };
        var profileKey = string.Join(",", targetProfiles);
        var embeddingModel = string.Join(",", targetProfiles.Select(p => profileProvider?.Get(p)?.EmbeddingModel ?? "default"));
        var dimensionsKey = string.Join(",", targetProfiles.Select(p => profileProvider?.Get(p)?.EmbeddingDimensions ?? 0));
        var indexVersion = $"{dimensionsKey}:{snapshotProvider?.Current.Version ?? 0}";
        var filterKey = $"{searchFilter.DocumentType}|{searchFilter.Source}|{searchFilter.IncludeSuperseded}|{query.TopK}";

        if (!isGraphImpactQuery &&
            retrievalCache is not null &&
            retrievalCache.TryGet(query.Query, query.CallerPrincipals, filterKey, profileKey, embeddingModel, indexVersion, out var cached) &&
            cached is not null)
        {
            return cached;
        }

        var startEpoch = retrievalCache?.CurrentEpoch ?? 0;

        var expansion = isGraphImpactQuery
            ? await ExpandGraphAsync(query, cancellationToken)
            : null;
        var graphImpact = expansion is null
            ? null
            : new GraphImpactSummaryDto(expansion.SeedNodeId, expansion.SeedDisplayName, expansion.AffectedServices, expansion.Truncated);

        HybridSearchResult result;
        bool degraded;
        if (targetProfiles.Count == 1)
        {
            var branch = await SearchProfileAsync(query, targetProfiles[0], searchFilter, candidateCap: null, cancellationToken);
            degraded = branch.DegradedToKeywordOnly;
            var candidates = expansion is null
                ? branch.Candidates
                : FuseByRank([branch, ToGraphBranch(expansion, branch.FinalTopK)], query.TopK is > 0 ? query.TopK.Value : branch.FinalTopK);
            result = new HybridSearchResult(
                candidates.Select(MapToHit).ToArray(),
                branch.UsedExactFallback,
                branch.Reranked,
                branch.TimedOut,
                graphImpact);
        }
        else
        {
            (result, degraded) = await SearchAcrossProfilesAsync(query, targetProfiles, searchFilter, cancellationToken, expansion, graphImpact);
        }

        if (!isGraphImpactQuery && !degraded)
            retrievalCache?.TrySet(query.Query, query.CallerPrincipals, filterKey, profileKey, embeddingModel, indexVersion, startEpoch, result);

        return result;
    }

    private async Task<(HybridSearchResult Result, bool Degraded)> SearchAcrossProfilesAsync(
        HybridSearchQuery query,
        IReadOnlyList<string> profiles,
        RetrievalFilter filter,
        CancellationToken cancellationToken,
        GraphRagExpansion? expansion = null,
        GraphImpactSummaryDto? graphImpact = null)
    {
        var branchSettings = settingsProvider.GetRouterBranchSettings();
        var maxConcurrency = Math.Max(1, branchSettings.MaxConcurrentBranches);
        using var gate = new SemaphoreSlim(maxConcurrency, maxConcurrency);

        var outcomes = await Task.WhenAll(profiles.Select(profile =>
            RunBranchAsync(query, profile, filter, branchSettings.PerProfileCandidateLimit, gate, cancellationToken)));

        var succeeded = outcomes.Where(o => o.Result is not null).Select(o => o.Result!).ToArray();
        if (succeeded.Length == 0)
            ExceptionDispatchInfo.Capture(outcomes.First(o => o.Error is not null).Error!).Throw();

        var topK = query.TopK is > 0 ? query.TopK.Value : succeeded.Max(b => b.FinalTopK);
        // Graph evidence is one more rank-only list; its (absent) raw scores never meet vector/FTS scores.
        var fused = FuseByRank(expansion is null ? succeeded : [.. succeeded, ToGraphBranch(expansion, topK)], topK);
        var nonEmpty = succeeded.Where(b => b.Candidates.Count > 0).ToArray();
        var degraded = succeeded.Length < profiles.Count || succeeded.Any(b => b.DegradedToKeywordOnly);

        var result = new HybridSearchResult(
            fused.Select(MapToHit).ToArray(),
            succeeded.Any(b => b.UsedExactFallback),
            Reranked: nonEmpty.Length > 0 && nonEmpty.All(b => b.Reranked),
            RerankerTimedOut: succeeded.Any(b => b.TimedOut),
            graphImpact);

        return (result, degraded);
    }

    private async Task<(BranchResult? Result, Exception? Error)> RunBranchAsync(
        HybridSearchQuery query,
        string profile,
        RetrievalFilter filter,
        int candidateCap,
        SemaphoreSlim gate,
        CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return (await SearchProfileAsync(query, profile, filter, candidateCap, cancellationToken), null);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Exception details are not logged: provider/store messages may echo the user's query.
            logger?.LogWarning(
                "Retrieval branch for index profile '{IndexProfile}' failed with {ExceptionType}; fusing the remaining profiles.",
                profile,
                ex.GetType().Name);
            return (null, ex);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<BranchResult> SearchProfileAsync(
        HybridSearchQuery query,
        string profile,
        RetrievalFilter filter,
        int? candidateCap,
        CancellationToken cancellationToken)
    {
        var settings = settingsProvider.GetForProfile(profile);

        float[] queryEmbedding = [];
        var degradedToKeywordOnly = false;
        try
        {
            var embedResult = await embeddingService.EmbedAsync(
                [query.Query],
                profile,
                cancellationToken);
            if (embedResult.Vectors.Count > 0)
                queryEmbedding = embedResult.Vectors[0];
        }
        catch (Exception ex) when (IsTransientEmbeddingOutage(ex) && !cancellationToken.IsCancellationRequested)
        {
            logger?.LogWarning(
                "Embedding provider unavailable for index profile '{IndexProfile}' ({ExceptionType}); degrading to authorized keyword-only FTS retrieval.",
                profile,
                ex.GetType().Name);
            queryEmbedding = [];
            degradedToKeywordOnly = true;
        }

        var batch = await readStore.SearchCandidatesAsync(
            new HybridReadStoreRequest(
                query.Query,
                queryEmbedding,
                profile,
                query.CallerPrincipals,
                filter,
                candidateCap.HasValue ? Math.Min(settings.CandidateLimit, candidateCap.Value) : settings.CandidateLimit),
            cancellationToken);

        var effectiveTopK = query.TopK is > 0 ? query.TopK.Value : settings.FinalTopK;

        var fused = ranker.Fuse(
            batch.VectorCandidates,
            batch.FtsCandidates,
            queryEmbedding.Length == 0 ? 0.0 : settings.VectorWeight,
            settings.FtsWeight,
            settings.RrfK,
            topK: null);

        // Reranking stays inside the branch; cross-encoder scores are never compared across profiles.
        var rerankOutcome = await reranker.RerankAsync(
            query.Query,
            fused,
            effectiveTopK,
            cancellationToken);

        return new BranchResult(
            rerankOutcome.Candidates.Select(c => c with { IndexProfile = profile }).ToArray(),
            batch.UsedExactFallback,
            rerankOutcome.Reranked,
            rerankOutcome.TimedOut,
            settings.FinalTopK,
            degradedToKeywordOnly);
    }

    private async Task<GraphRagExpansion?> ExpandGraphAsync(HybridSearchQuery query, CancellationToken cancellationToken)
    {
        if (graphRagExpander is not { Enabled: true })
            return null;

        try
        {
            return await graphRagExpander.ExpandAsync(query.Query, query.CallerPrincipals, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Graph expansion is additive: on failure the search degrades to plain hybrid retrieval.
            logger?.LogWarning("GraphRAG expansion failed with {ExceptionType}; continuing without graph evidence.", ex.GetType().Name);
            return null;
        }
    }

    private static bool IsTransientEmbeddingOutage(Exception ex) =>
        ex is HttpRequestException or IOException or TimeoutException ||
        ex.GetType().Namespace?.StartsWith("Polly", StringComparison.Ordinal) == true;

    // Rank-only RRF across profiles: raw similarity scores from different embedding models are never compared.
    private static IReadOnlyList<RetrievalCandidate> FuseByRank(IReadOnlyList<BranchResult> branches, int topK)
    {
        var fused = new Dictionary<Guid, (RetrievalCandidate Candidate, double Score, int BranchOrder)>();

        for (var branchOrder = 0; branchOrder < branches.Count; branchOrder++)
        {
            var candidates = branches[branchOrder].Candidates;
            for (var rank = 1; rank <= candidates.Count; rank++)
            {
                var candidate = candidates[rank - 1];
                var contribution = 1.0 / (CrossProfileRrfK + rank);
                fused[candidate.ChunkId] = fused.TryGetValue(candidate.ChunkId, out var existing)
                    ? existing with { Score = existing.Score + contribution }
                    : (candidate, contribution, branchOrder);
            }
        }

        return fused.Values
            .OrderByDescending(e => e.Score)
            .ThenBy(e => e.BranchOrder)
            .ThenBy(e => e.Candidate.ChunkId)
            .Take(topK)
            .Select(e => e.Candidate)
            .ToArray();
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
                    candidate.CodeLocator.SymbolName),
            candidate.IndexProfile,
            candidate.ApiLocator is null
                ? null
                : new ApiChunkLocatorDto(
                    candidate.ApiLocator.ContractId,
                    candidate.ApiLocator.RelativePath,
                    candidate.ApiLocator.CommitSha,
                    candidate.ApiLocator.OperationIdentifier,
                    candidate.ApiLocator.Kind,
                    candidate.ApiLocator.Method,
                    candidate.ApiLocator.PathOrTopic));

    private static BranchResult ToGraphBranch(GraphRagExpansion expansion, int finalTopK) =>
        new(expansion.EvidenceHits.Select(ToCandidate).ToArray(), UsedExactFallback: false, Reranked: false, TimedOut: false, finalTopK);

    private static RetrievalCandidate ToCandidate(HybridSearchHitDto hit) =>
        new(
            hit.ChunkId,
            hit.DocumentId,
            hit.Ordinal,
            hit.Content,
            new ChunkLocator(StartLine: hit.Locator.StartLine, EndLine: hit.Locator.EndLine),
            hit.Title,
            hit.DocumentType,
            hit.RevisionLabel,
            hit.IsCurrentRevision,
            hit.Source,
            VectorScore: null,
            FtsScore: null,
            CodeLocator: hit.CodeLocator is null
                ? null
                : new CodeChunkLocator(
                    hit.CodeLocator.Repo,
                    hit.CodeLocator.Path,
                    hit.CodeLocator.CommitSha,
                    hit.CodeLocator.StartLine,
                    hit.CodeLocator.EndLine,
                    hit.CodeLocator.SymbolName),
            IndexProfile: hit.IndexProfile);
}
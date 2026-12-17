using Hemou.Application.Retrieval.Contracts;

namespace Hemou.Application.Conversation;

public sealed class AbstentionPolicy
{
    public const string DefaultAbstentionMessage =
        "I do not have sufficient supporting sources in the authorized knowledge base to answer that question.";

    public AbstentionDecision Evaluate(HybridSearchResult searchResult, ConversationRagSettings settings)
    {
        ArgumentNullException.ThrowIfNull(searchResult);
        ArgumentNullException.ThrowIfNull(settings);

        if (searchResult.Hits.Count == 0)
            return new AbstentionDecision(ShouldAbstain: true, DefaultAbstentionMessage);

        // Authorized service-graph evidence is supporting evidence on its own; it carries no vector/FTS scores.
        if (searchResult.GraphImpact is not null &&
            searchResult.Hits.Any(h => h.Source == GraphImpactSummaryDto.EvidenceSource))
        {
            return new AbstentionDecision(ShouldAbstain: false, null);
        }

        if (searchResult.Reranked && !searchResult.RerankerTimedOut)
        {
            var passesReranker = searchResult.Hits.Any(h =>
                h.RerankerScore.HasValue &&
                h.RerankerScore.Value >= settings.AbstentionRerankerThreshold);

            return passesReranker
                ? new AbstentionDecision(ShouldAbstain: false, null)
                : new AbstentionDecision(ShouldAbstain: true, DefaultAbstentionMessage);
        }

        // Fallback when reranker is disabled/timed out/failed: min vector similarity AND keyword (FTS) hit.
        // NEVER uses RRF score.
        var passesFallback = searchResult.Hits.Any(h =>
            (h.VectorScore ?? 0.0) >= settings.AbstentionFallbackMinVectorScore &&
            (!settings.AbstentionFallbackRequireKeywordHit || (h.FtsScore ?? 0.0) > 0.0));

        return passesFallback
            ? new AbstentionDecision(ShouldAbstain: false, null)
            : new AbstentionDecision(ShouldAbstain: true, DefaultAbstentionMessage);
    }
}

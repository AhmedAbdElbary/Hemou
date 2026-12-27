using Hemou.Application.Admin;
using Hemou.Application.Knowledge.Contracts;
using Hemou.Domain.Knowledge;

namespace Hemou.Application.Security;

public sealed class ExternalAiEgressPolicy
{
    public ExternalAiEgressDecision Evaluate(
        AdminSourceDto? source,
        AdminAiProviderDto provider,
        IngestionAiStage stage,
        bool hasLocalFallback,
        bool localFallbackEmbeddingDimensionsMatch = true)
    {
        ArgumentNullException.ThrowIfNull(provider);

        if (!provider.IsExternal)
            return new ExternalAiEgressDecision(ExternalAiEgressDecisionKind.Allow);

        string? denialReason = null;
        if (source is null)
        {
            denialReason = "source_not_found";
        }
        else if (!source.AllowExternalAiEgress)
        {
            denialReason = "source_egress_not_opted_in";
        }
        else if (source.DataClassification is not (DataClassification.Public or DataClassification.Internal))
        {
            denialReason = $"data_classification_{source.DataClassification.ToString().ToLowerInvariant()}";
        }

        if (denialReason is null)
            return new ExternalAiEgressDecision(ExternalAiEgressDecisionKind.Allow);

        if (stage == IngestionAiStage.Embedding)
        {
            if (hasLocalFallback && localFallbackEmbeddingDimensionsMatch)
                return new ExternalAiEgressDecision(ExternalAiEgressDecisionKind.FallbackLocal, denialReason);

            var reason = hasLocalFallback
                ? $"{denialReason};embedding_dimension_mismatch"
                : denialReason;
            return new ExternalAiEgressDecision(ExternalAiEgressDecisionKind.Deny, reason);
        }

        return hasLocalFallback
            ? new ExternalAiEgressDecision(ExternalAiEgressDecisionKind.FallbackLocal, denialReason)
            : new ExternalAiEgressDecision(ExternalAiEgressDecisionKind.Deny, denialReason);
    }
}

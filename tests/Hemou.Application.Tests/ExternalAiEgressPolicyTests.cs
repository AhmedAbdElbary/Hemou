using Hemou.Application.Admin;
using Hemou.Application.Knowledge.Contracts;
using Hemou.Application.Security;
using Hemou.Domain.Knowledge;

namespace Hemou.Application.Tests;

public sealed class ExternalAiEgressPolicyTests
{
    private readonly ExternalAiEgressPolicy _policy = new();

    private static AdminAiProviderDto ExternalProvider => new(
        "ext-1", "Embedding", "OpenAI", "https://api.openai.com", "text-embedding-3-small",
        null, "env:OPENAI_KEY", true, true, SupportsEmbeddings: true, IsExternal: true, EmbeddingDimensions: 1024);

    private static AdminAiProviderDto LocalProvider => new(
        "loc-1", "Embedding", "Ollama", "http://127.0.0.1:11434", "qwen3-embedding:0.6b",
        null, null, false, true, SupportsEmbeddings: true, IsExternal: false, EmbeddingDimensions: 1024);

    [Theory]
    [InlineData(DataClassification.Public)]
    [InlineData(DataClassification.Internal)]
    public void OptedInPublicOrInternalSource_AllowsExternalProvider(DataClassification classification)
    {
        var source = CreateSource(allowExternal: true, classification);
        var decision = _policy.Evaluate(source, ExternalProvider, IngestionAiStage.Embedding, hasLocalFallback: true, localFallbackEmbeddingDimensionsMatch: true);

        Assert.Equal(ExternalAiEgressDecisionKind.Allow, decision.Kind);
        Assert.Null(decision.Reason);
    }

    [Theory]
    [InlineData(DataClassification.Confidential)]
    [InlineData(DataClassification.Restricted)]
    public void ConfidentialOrRestrictedSource_DeniesExternalAndFallsBackForExtractionAndOcr(DataClassification classification)
    {
        var source = CreateSource(allowExternal: true, classification);

        var extractDecision = _policy.Evaluate(source, ExternalProvider, IngestionAiStage.Extraction, hasLocalFallback: true);
        Assert.Equal(ExternalAiEgressDecisionKind.FallbackLocal, extractDecision.Kind);
        Assert.Contains(classification.ToString().ToLowerInvariant(), extractDecision.Reason);

        var ocrDecision = _policy.Evaluate(source, ExternalProvider, IngestionAiStage.Ocr, hasLocalFallback: true);
        Assert.Equal(ExternalAiEgressDecisionKind.FallbackLocal, ocrDecision.Kind);
    }

    [Fact]
    public void NonOptedInSource_DeniesExternalEmbeddingWhenFallbackDimensionsDiffer()
    {
        var source = CreateSource(allowExternal: false, DataClassification.Public);
        var decision = _policy.Evaluate(
            source,
            ExternalProvider,
            IngestionAiStage.Embedding,
            hasLocalFallback: true,
            localFallbackEmbeddingDimensionsMatch: false);

        Assert.Equal(ExternalAiEgressDecisionKind.Deny, decision.Kind);
        Assert.Contains("source_egress_not_opted_in", decision.Reason);
        Assert.Contains("embedding_dimension_mismatch", decision.Reason);
    }

    [Fact]
    public void NonExternalProvider_IsAlwaysAllowed()
    {
        var source = CreateSource(allowExternal: false, DataClassification.Restricted);
        var decision = _policy.Evaluate(source, LocalProvider, IngestionAiStage.Embedding, hasLocalFallback: false);

        Assert.Equal(ExternalAiEgressDecisionKind.Allow, decision.Kind);
    }

    private static AdminSourceDto CreateSource(bool allowExternal, DataClassification classification) =>
        new("src-1", "Document", ".", "docs", ["group:eng"], true, DateTimeOffset.UtcNow, allowExternal, classification, true);
}

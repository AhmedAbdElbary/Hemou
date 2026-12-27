using Hemou.SharedKernel;

namespace Hemou.Application.Admin.Commands;

internal static class AdminIndexProfileProviderBindingValidator
{
    public static async ValueTask<(string? EmbeddingId, string? ExtractionId, string? OcrId, DomainError? Error)> ValidateAsync(
        IAdminConfigurationReadStore readStore,
        string profileName,
        int profileEmbeddingDimensions,
        string? embeddingProviderId,
        string? extractionProviderId,
        string? ocrProviderId,
        CancellationToken cancellationToken)
    {
        var embeddingId = NormalizeId(embeddingProviderId);
        var extractionId = NormalizeId(extractionProviderId);
        var ocrId = NormalizeId(ocrProviderId);

        if (embeddingId is null && extractionId is null && ocrId is null)
            return (null, null, null, null);

        var providers = await readStore.ListAiProvidersAsync(cancellationToken);
        var providerMap = providers.ToDictionary(p => p.Id, StringComparer.Ordinal);

        if (embeddingId is not null)
        {
            var err = ValidateStageProvider(providerMap, embeddingId, "embedding", p => p.SupportsEmbeddings);
            if (err is not null)
                return (embeddingId, extractionId, ocrId, err);

            var embProvider = providerMap[embeddingId];
            if (embProvider.EmbeddingDimensions.HasValue &&
                embProvider.EmbeddingDimensions.Value != profileEmbeddingDimensions)
            {
                return (embeddingId, extractionId, ocrId, new DomainError(
                    "admin.embedding_dimension_mismatch",
                    $"Embedding provider '{embProvider.Id}' declares {embProvider.EmbeddingDimensions.Value} dimensions, but profile '{profileName}' requires {profileEmbeddingDimensions}."));
            }
        }

        if (extractionId is not null)
        {
            var err = ValidateStageProvider(providerMap, extractionId, "extraction", p => p.SupportsExtraction);
            if (err is not null)
                return (embeddingId, extractionId, ocrId, err);
        }

        if (ocrId is not null)
        {
            var err = ValidateStageProvider(providerMap, ocrId, "ocr", p => p.SupportsOcr);
            if (err is not null)
                return (embeddingId, extractionId, ocrId, err);
        }

        return (embeddingId, extractionId, ocrId, null);
    }

    private static string? NormalizeId(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : id.Trim();

    private static DomainError? ValidateStageProvider(
        Dictionary<string, AdminAiProviderDto> providerMap,
        string providerId,
        string stageName,
        Func<AdminAiProviderDto, bool> hasCapability)
    {
        if (!providerMap.TryGetValue(providerId, out var provider))
        {
            return new DomainError(
                "admin.invalid_ai_provider",
                $"AI provider '{providerId}' does not exist.");
        }

        if (!provider.IsActive)
        {
            return new DomainError(
                "admin.ai_provider_inactive",
                $"AI provider '{providerId}' is not active.");
        }

        if (!hasCapability(provider))
        {
            return new DomainError(
                "admin.ai_provider_capability_mismatch",
                $"AI provider '{providerId}' does not support stage '{stageName}'.");
        }

        return null;
    }
}

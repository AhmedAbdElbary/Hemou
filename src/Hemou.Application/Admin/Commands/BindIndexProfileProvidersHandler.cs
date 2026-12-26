using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed class BindIndexProfileProvidersHandler(
    IAdminConfigurationReadStore readStore,
    IAdminConfigurationRepository repository,
    IUnitOfWork unitOfWork,
    IIntegrationEventOutbox outbox,
    IAdminConfigurationSnapshotProvider? snapshotProvider = null)
    : ICommandHandler<BindIndexProfileProvidersCommand, Result<AdminIndexProfileDto>>
{
    public async ValueTask<Result<AdminIndexProfileDto>> Handle(
        BindIndexProfileProvidersCommand command,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Name))
        {
            return Result.Failure<AdminIndexProfileDto>(new DomainError(
                "admin.index_profile_not_found",
                "Index profile name is required."));
        }

        var trimmedName = command.Name.Trim();
        var profiles = await readStore.ListIndexProfilesAsync(cancellationToken);
        var profile = profiles.FirstOrDefault(p => string.Equals(p.Name, trimmedName, StringComparison.Ordinal));
        if (profile is null)
        {
            return Result.Failure<AdminIndexProfileDto>(new DomainError(
                "admin.index_profile_not_found",
                $"Index profile '{trimmedName}' was not found."));
        }

        var providers = await readStore.ListAiProvidersAsync(cancellationToken);
        var providerMap = providers.ToDictionary(p => p.Id, StringComparer.Ordinal);

        var embeddingId = NormalizeId(command.Request.EmbeddingProviderId);
        var extractionId = NormalizeId(command.Request.ExtractionProviderId);
        var ocrId = NormalizeId(command.Request.OcrProviderId);

        if (embeddingId is not null)
        {
            var err = ValidateStageProvider(providerMap, embeddingId, "embedding", p => p.SupportsEmbeddings);
            if (err is not null)
                return Result.Failure<AdminIndexProfileDto>(err);

            var embProvider = providerMap[embeddingId];
            if (embProvider.EmbeddingDimensions.HasValue &&
                embProvider.EmbeddingDimensions.Value != profile.EmbeddingDimensions)
            {
                return Result.Failure<AdminIndexProfileDto>(new DomainError(
                    "admin.embedding_dimension_mismatch",
                    $"Embedding provider '{embProvider.Id}' declares {embProvider.EmbeddingDimensions.Value} dimensions, but profile '{profile.Name}' requires {profile.EmbeddingDimensions}."));
            }
        }

        if (extractionId is not null)
        {
            var err = ValidateStageProvider(providerMap, extractionId, "extraction", p => p.SupportsExtraction);
            if (err is not null)
                return Result.Failure<AdminIndexProfileDto>(err);
        }

        if (ocrId is not null)
        {
            var err = ValidateStageProvider(providerMap, ocrId, "ocr", p => p.SupportsOcr);
            if (err is not null)
                return Result.Failure<AdminIndexProfileDto>(err);
        }

        var updated = profile with
        {
            EmbeddingProviderId = embeddingId,
            ExtractionProviderId = extractionId,
            OcrProviderId = ocrId
        };

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var (dto, changed) = await repository.UpsertIndexProfileAsync(trimmedName, updated, cancellationToken);
            outbox.Enqueue(new AdminChangeAuditedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
                command.ActorPrincipal,
                "AdminIndexProfileProvidersBound",
                $"index-profile:{trimmedName}",
                changed,
                0));

            await unitOfWork.CommitAsync(cancellationToken);
            if (snapshotProvider is not null)
                await snapshotProvider.RefreshAsync(cancellationToken);

            return Result.Success(dto);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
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

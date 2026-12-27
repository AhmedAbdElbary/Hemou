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

        var (embeddingId, extractionId, ocrId, validationError) =
            await AdminIndexProfileProviderBindingValidator.ValidateAsync(
                readStore,
                profile.Name,
                profile.EmbeddingDimensions,
                command.Request.EmbeddingProviderId,
                command.Request.ExtractionProviderId,
                command.Request.OcrProviderId,
                cancellationToken);
        if (validationError is not null)
            return Result.Failure<AdminIndexProfileDto>(validationError);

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
}

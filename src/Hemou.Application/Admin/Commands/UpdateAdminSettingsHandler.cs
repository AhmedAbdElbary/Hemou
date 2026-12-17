using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Application.Retrieval.Contracts;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed class UpdateAdminSettingsHandler(
    IAdminConfigurationRepository repository,
    IAdminConfigurationSnapshotProvider snapshotProvider,
    IUnitOfWork unitOfWork,
    IIntegrationEventOutbox outbox,
    IRetrievalCache? retrievalCache = null,
    IRetrievalCacheMutationTracker? cacheMutationTracker = null)
    : ICommandHandler<UpdateAdminSettingsCommand, Result<AdminSettingsDto>>
{
    public async ValueTask<Result<AdminSettingsDto>> Handle(
        UpdateAdminSettingsCommand command,
        CancellationToken cancellationToken)
    {
        var req = command.Request;
        if (req.MaxUploadBytes <= 0 ||
            req.WorkerTimeoutSeconds <= 0 ||
            req.WorkerMemoryMb < 64 ||
            req.RetrievalCacheTtlSeconds <= 0)
        {
            return Result.Failure<AdminSettingsDto>(new DomainError(
                "admin.invalid_settings",
                "Settings numeric bounds are invalid."));
        }

        if (req.RetrievalCacheEnabled && retrievalCache is null)
        {
            return Result.Failure<AdminSettingsDto>(new DomainError(
                "admin.invalid_settings",
                "Retrieval caching cannot be enabled in split-role mode (Hemou:Runtime:Role=Api or Worker) until cross-process cache invalidation (Work Item A2) is implemented."));
        }

        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var (dto, changed) = await repository.UpdateSettingsAsync(req, cancellationToken);
            outbox.Enqueue(new AdminChangeAuditedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
                command.ActorPrincipal,
                "AdminSettingsUpdated",
                "settings:global",
                changed,
                0));

            cacheMutationTracker?.MarkDirty("admin-settings");
            await unitOfWork.CommitAsync(cancellationToken);
            await snapshotProvider.RefreshAsync(cancellationToken);
            retrievalCache?.InvalidateAll();
            return Result.Success(dto);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }
}

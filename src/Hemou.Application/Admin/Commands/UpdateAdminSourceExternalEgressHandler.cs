using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed class UpdateAdminSourceExternalEgressHandler(
    IAdminConfigurationReadStore readStore,
    IAdminConfigurationRepository repository,
    IAdminConfigurationSnapshotProvider snapshotProvider,
    IUnitOfWork unitOfWork,
    IIntegrationEventOutbox outbox,
    IRetrievalCache? retrievalCache = null,
    IRetrievalCacheMutationTracker? cacheMutationTracker = null)
    : ICommandHandler<UpdateAdminSourceExternalEgressCommand, Result<AdminSourceDto>>
{
    public async ValueTask<Result<AdminSourceDto>> Handle(
        UpdateAdminSourceExternalEgressCommand command,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Name))
        {
            return Result.Failure<AdminSourceDto>(new DomainError(
                "admin.source_not_found",
                "Source name is required."));
        }

        var req = command.Request;
        if (req.AllowExternalAiEgress &&
            req.DataClassification is DataClassification.Confidential or DataClassification.Restricted)
        {
            return Result.Failure<AdminSourceDto>(new DomainError(
                "admin.egress_not_allowed_for_classification",
                $"External AI egress cannot be enabled for '{req.DataClassification}' sources."));
        }

        var trimmedName = command.Name.Trim();
        var sources = await readStore.ListSourcesAsync(cancellationToken);
        var source = sources.FirstOrDefault(s => string.Equals(s.Name, trimmedName, StringComparison.Ordinal));
        if (source is null)
        {
            return Result.Failure<AdminSourceDto>(new DomainError(
                "admin.source_not_found",
                $"Source '{trimmedName}' was not found."));
        }

        var updated = source with
        {
            AllowExternalAiEgress = req.AllowExternalAiEgress,
            DataClassification = req.DataClassification,
            PiiRedactionBeforeExternal = req.PiiRedactionBeforeExternal
        };

        retrievalCache?.InvalidateAll();
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var (dto, changed) = await repository.UpsertSourceAsync(trimmedName, updated, cancellationToken);
            outbox.Enqueue(new AdminChangeAuditedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
                command.ActorPrincipal,
                "AdminSourceExternalEgressUpdated",
                $"source:{trimmedName}",
                changed,
                dto.AllowedPrincipals.Count));

            cacheMutationTracker?.MarkDirty("admin-source-egress");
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

using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed class UpsertAdminSourceHandler(
    IAdminConfigurationRepository repository,
    IAdminConfigurationSnapshotProvider snapshotProvider,
    IUnitOfWork unitOfWork,
    IIntegrationEventOutbox outbox)
    : ICommandHandler<UpsertAdminSourceCommand, Result<AdminSourceDto>>
{
    public async ValueTask<Result<AdminSourceDto>> Handle(UpsertAdminSourceCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Name) ||
            command.Name.Length > 64 ||
            command.Request.AllowedPrincipals is null ||
            command.Request.AllowedPrincipals.Count == 0)
        {
            return Result.Failure<AdminSourceDto>(new DomainError(
                "admin.invalid_source",
                "Source name (<= 64 chars) and at least one allowed principal are required."));
        }

        var trimmedName = command.Name.Trim();
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var (dto, changed) = await repository.UpsertSourceAsync(trimmedName, command.Request, cancellationToken);
            outbox.Enqueue(new AdminChangeAuditedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
                command.ActorPrincipal,
                "AdminSourceUpserted",
                $"source:{trimmedName}",
                changed,
                dto.AllowedPrincipals.Count));

            await unitOfWork.CommitAsync(cancellationToken);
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

using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed class UpsertAdminTemplateHandler(
    IAdminConfigurationRepository repository,
    IAdminConfigurationSnapshotProvider snapshotProvider,
    IUnitOfWork unitOfWork,
    IIntegrationEventOutbox outbox)
    : ICommandHandler<UpsertAdminTemplateCommand, Result<AdminTemplateDto>>
{
    public async ValueTask<Result<AdminTemplateDto>> Handle(UpsertAdminTemplateCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Id) ||
            command.Request.SignatureRules is null ||
            command.Request.SignatureRules.Count == 0)
        {
            return Result.Failure<AdminTemplateDto>(new DomainError(
                "admin.invalid_template",
                "Template id and signatureRules are required."));
        }

        foreach (var z in command.Request.Zones ?? [])
        {
            if (z.NormalizedLeft < 0 || z.NormalizedRight > 1 || z.NormalizedLeft >= z.NormalizedRight ||
                z.NormalizedBottom < 0 || z.NormalizedTop > 1 || z.NormalizedBottom >= z.NormalizedTop)
            {
                return Result.Failure<AdminTemplateDto>(new DomainError(
                    "admin.invalid_template_zone",
                    $"Invalid normalized coordinates for zone '{z.FieldName}'."));
            }
        }

        var trimmedId = command.Id.Trim();
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var (dto, changed) = await repository.UpsertTemplateAsync(trimmedId, command.Request, cancellationToken);
            outbox.Enqueue(new AdminChangeAuditedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
                command.ActorPrincipal,
                "AdminTemplateUpserted",
                $"template:{trimmedId}",
                changed,
                0));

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

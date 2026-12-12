using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Admin.Commands;

public sealed class RetryAdminJobHandler(
    IAdminConfigurationRepository repository,
    IUnitOfWork unitOfWork,
    IIntegrationEventOutbox outbox,
    IIngestionWakeupSignal wakeupSignal)
    : ICommandHandler<RetryAdminJobCommand, Result<AdminJobDto>>
{
    public async ValueTask<Result<AdminJobDto>> Handle(RetryAdminJobCommand command, CancellationToken cancellationToken)
    {
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            var (job, statusCode, error) = await repository.RetryJobAsync(command.JobId, cancellationToken);
            if (job is null || statusCode != 200)
            {
                await unitOfWork.RollbackAsync(CancellationToken.None);
                var code = statusCode == 404 ? "admin.job_not_found" : "admin.job_conflict";
                return Result.Failure<AdminJobDto>(new DomainError(code, error ?? "Unable to retry job."));
            }

            outbox.Enqueue(new AdminChangeAuditedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
                command.ActorPrincipal,
                "AdminJobRetried",
                $"job:{command.JobId:D}",
                true,
                0));

            await unitOfWork.CommitAsync(cancellationToken);
            wakeupSignal.Signal();
            return Result.Success(job);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }
}

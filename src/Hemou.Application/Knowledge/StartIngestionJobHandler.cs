using Hemou.Application.Common;
using Hemou.Domain.Knowledge;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Knowledge;

public sealed class StartIngestionJobHandler(
    IIngestionSourceRegistry sourceRegistry,
    IIngestionJobRepository jobRepository,
    IUnitOfWork unitOfWork,
    IIngestionWakeupSignal wakeupSignal)
    : ICommandHandler<StartIngestionJobCommand, Result<Guid>>
{
    public async ValueTask<Result<Guid>> Handle(
        StartIngestionJobCommand command,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Source) || sourceRegistry.Get(command.Source) is null)
        {
            return Result.Failure<Guid>(new DomainError(
                "ingestion.unknown_source",
                $"Ingestion source '{command.Source}' is not configured."));
        }

        if (await jobRepository.HasActiveJobForSourceAsync(command.Source, cancellationToken))
        {
            return Result.Failure<Guid>(new DomainError(
                "ingestion.conflict",
                $"An active ingestion job already exists for source '{command.Source}'."));
        }

        var job = IngestionJob.Create(Guid.NewGuid(), command.Source, IngestionJobKind.FullSync);
        jobRepository.Add(job);

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex) when (IsUniqueViolation(ex))
        {
            return Result.Failure<Guid>(new DomainError(
                "ingestion.conflict",
                $"An active ingestion job already exists for source '{command.Source}'."));
        }

        wakeupSignal.Signal();
        return Result.Success(job.Id);
    }

    private static bool IsUniqueViolation(Exception ex)
    {
        var current = ex;
        while (current is not null)
        {
            var sqlState = current.GetType().GetProperty("SqlState")?.GetValue(current) as string;
            if (string.Equals(sqlState, "23505", StringComparison.Ordinal))
                return true;
            current = current.InnerException;
        }

        return false;
    }
}

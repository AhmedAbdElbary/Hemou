namespace Hemou.Application.Identity.Contracts;

public interface IDataSubjectDeletionStepTracker
{
    Task MarkStepCompletedAsync(
        Guid requestId,
        string stepName,
        CancellationToken cancellationToken = default);
}

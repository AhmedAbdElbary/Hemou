namespace Hemou.Domain.Identity;

public interface IDataSubjectRequestRepository
{
    Task<DataSubjectRequest?> GetByIdAsync(DataSubjectRequestId id, CancellationToken cancellationToken = default);
    Task AddAsync(DataSubjectRequest request, CancellationToken cancellationToken = default);
}

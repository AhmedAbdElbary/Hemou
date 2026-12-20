namespace Hemou.Application.Identity.Privacy;

public interface IDataSubjectRequestReadStore
{
    Task<DataSubjectRequestDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DataSubjectRequestDto>> ListAsync(
        string? subjectId,
        CancellationToken cancellationToken = default);
}

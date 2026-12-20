namespace Hemou.Application.Retrieval.Contracts;

public interface IRetrievalDsrRedactor
{
    Task RedactPersonalDataAsync(
        IReadOnlyCollection<Guid> affectedDocumentIds,
        IReadOnlyCollection<string> piiFieldNames,
        string subjectId,
        string pseudonym,
        CancellationToken cancellationToken = default);
}

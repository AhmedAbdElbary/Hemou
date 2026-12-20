namespace Hemou.Application.Retrieval.Contracts;

public interface IRetrievalDsrRedactor
{
    Task RedactPersonalDataAsync(
        IReadOnlyCollection<Guid> affectedDocumentIds,
        IReadOnlyCollection<string> piiFieldNames,
        string subjectId,
        IReadOnlyCollection<string> subjectAliases,
        string pseudonym,
        CancellationToken cancellationToken = default);
}

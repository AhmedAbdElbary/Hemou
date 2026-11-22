namespace Hemou.Application.Workflow.Contracts;

public interface IDocumentAclChecker
{
    Task<bool> HasAccessToAllAsync(
        IReadOnlyCollection<Guid> documentIds,
        IReadOnlyCollection<string> callerPrincipals,
        CancellationToken cancellationToken = default);
}

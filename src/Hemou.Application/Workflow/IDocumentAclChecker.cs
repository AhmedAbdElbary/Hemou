namespace Hemou.Application.Workflow;

public interface IDocumentAclChecker
{
    Task<bool> HasAccessToAllAsync(
        IReadOnlyCollection<Guid> documentIds,
        IReadOnlyCollection<string> callerPrincipals,
        CancellationToken cancellationToken = default);
}

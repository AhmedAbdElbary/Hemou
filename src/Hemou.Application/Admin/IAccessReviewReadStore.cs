namespace Hemou.Application.Admin;

public interface IAccessReviewReadStore
{
    Task<IReadOnlyList<PrincipalAclGrantDto>> ListPrincipalAclGrantsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ObservedPrincipalDto>> ListObservedPrincipalsAsync(CancellationToken cancellationToken = default);
}

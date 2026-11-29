using Hemou.Application.SoftwareKnowledge.Contracts;

namespace Hemou.Application.SoftwareKnowledge;

public interface ICodeRepositoryReadStore
{
    Task<IReadOnlyList<CodeRepositoryDto>> ListAsync(
        IReadOnlyCollection<string> callerPrincipals,
        CancellationToken cancellationToken = default);
}

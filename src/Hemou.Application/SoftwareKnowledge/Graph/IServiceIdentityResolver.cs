using Hemou.Domain.SoftwareKnowledge.Graph;

namespace Hemou.Application.SoftwareKnowledge.Graph;

/// <summary>Maps repository, contract, manifest and host names to canonical service keys via configured aliases.</summary>
public interface IServiceIdentityResolver
{
    CanonicalNodeKey ResolveService(string name);

    /// <summary>
    /// Resolves a URL host (first DNS label) to a service key, or <see langword="null"/> when the host does not
    /// identify a service (empty, templated, IP literal or localhost).
    /// </summary>
    CanonicalNodeKey? ResolveHost(string? host);
}
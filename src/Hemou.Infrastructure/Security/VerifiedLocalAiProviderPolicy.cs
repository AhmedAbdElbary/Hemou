using Hemou.Application.Security;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Security;

public sealed class VerifiedLocalAiProviderPolicy(IOptions<ExternalAiOptions> options) : IVerifiedLocalAiProviderPolicy
{
    public bool IsVerifiablyLocal(string providerKind, string? endpoint) =>
        TrustedLocalAiEndpoint.IsVerifiablyLocalProvider(providerKind, endpoint, options.Value.TrustedLocalHosts);
}

namespace Hemou.Application.Security;

public interface IVerifiedLocalAiProviderPolicy
{
    bool IsVerifiablyLocal(string providerKind, string? endpoint);
}

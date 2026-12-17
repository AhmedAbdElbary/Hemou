namespace Hemou.Application.Security;

public interface ISecretResolver
{
    RedactedSecret Resolve(string secretRef);
    bool IsConfigured(string? secretRef);
}

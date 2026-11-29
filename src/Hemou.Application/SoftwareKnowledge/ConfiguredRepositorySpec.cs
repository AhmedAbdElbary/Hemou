namespace Hemou.Application.SoftwareKnowledge;

public sealed record ConfiguredRepositorySpec(
    string Name,
    string RemoteUrl,
    string Branch,
    IReadOnlyList<string> AllowedPrincipals,
    string? CredentialSecretName);

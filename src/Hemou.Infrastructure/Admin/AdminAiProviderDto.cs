namespace Hemou.Infrastructure.Admin;

public sealed record AdminAiProviderDto(
    string Id,
    string Role,
    string Provider,
    string Endpoint,
    string Model,
    string? DeploymentName,
    string? SecretRef,
    bool HasSecret,
    bool IsActive);

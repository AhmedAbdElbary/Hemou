namespace Hemou.Infrastructure.Admin;

public sealed record AdminAiProviderUpsertRequest(
    string Role,
    string Provider,
    string Endpoint,
    string Model,
    string? DeploymentName,
    string? SecretRef,
    bool IsActive);

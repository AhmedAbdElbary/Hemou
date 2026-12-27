namespace Hemou.Application.Admin;

public sealed record AdminAiProviderDto(
    string Id,
    string Role,
    string Provider,
    string Endpoint,
    string Model,
    string? DeploymentName,
    string? SecretRef,
    bool HasSecret,
    bool IsActive,
    bool SupportsEmbeddings = false,
    bool SupportsExtraction = false,
    bool SupportsOcr = false,
    string AuthScheme = "bearer",
    string? AuthHeaderName = null,
    bool IsExternal = false,
    int? EmbeddingDimensions = null,
    int? MaxRequestsPerMinute = null,
    long? MaxTokensPerDay = null);

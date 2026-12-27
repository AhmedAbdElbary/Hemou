namespace Hemou.Infrastructure.Admin;

internal sealed class AdminAiProviderReadRow
{
    public string Id { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public string Provider { get; set; } = string.Empty;
    public string Endpoint { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string? DeploymentName { get; set; }
    public string? SecretRef { get; set; }
    public bool IsActive { get; set; }
    public bool SupportsEmbeddings { get; set; }
    public bool SupportsExtraction { get; set; }
    public bool SupportsOcr { get; set; }
    public string AuthScheme { get; set; } = "bearer";
    public string? AuthHeaderName { get; set; }
    public bool IsExternal { get; set; }
    public int? EmbeddingDimensions { get; set; }
    public int? MaxRequestsPerMinute { get; set; }
    public long? MaxTokensPerDay { get; set; }
}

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
}

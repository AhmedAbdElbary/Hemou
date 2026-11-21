namespace Hemou.Application.Workflow;

public sealed record ToolsSettings(
    string InternalApiBaseUrl,
    int TimeoutSeconds,
    int RateLimitPerMinute,
    IReadOnlyList<string> EnabledTools,
    string TokenForwardingMode,
    string TargetAudience)
{
    public bool IsEnabled(string toolName) =>
        EnabledTools.Count == 0 ||
        EnabledTools.Contains(toolName, StringComparer.OrdinalIgnoreCase);
}

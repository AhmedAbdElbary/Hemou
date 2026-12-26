namespace Hemou.Application.Admin;

public sealed record AdminAiProviderTestConnectionResult(
    string Status,
    long LatencyMs,
    string Model,
    int? Dimensions = null,
    string? ErrorCode = null);

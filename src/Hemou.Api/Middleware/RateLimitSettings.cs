using System.ComponentModel.DataAnnotations;

namespace Hemou.Api.Middleware;

public sealed class RateLimitSettings
{
    [Range(1, 100_000)]
    public int ChatRequestsPerMinute { get; init; } = 30;

    [Range(1, 100_000)]
    public int UploadRequestsPerMinute { get; init; } = 20;

    [Range(1, 100_000)]
    public int ApiRequestsPerMinute { get; init; } = 300;
}

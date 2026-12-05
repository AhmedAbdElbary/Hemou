using System.ComponentModel.DataAnnotations;

namespace Hemou.Api.Middleware;

public sealed class SecurityOptions
{
    public const string SectionName = "Hemou:Security";

    public bool EnableHsts { get; init; } = true;

    public string CspPolicy { get; init; } =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'";

    public RateLimitSettings RateLimit { get; init; } = new();
}

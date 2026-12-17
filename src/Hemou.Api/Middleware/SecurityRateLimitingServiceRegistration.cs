using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Hemou.Api.Middleware;

public static class SecurityRateLimitingServiceRegistration
{
    public const string ChatPolicyName = "chat-stream";
    public const string UploadPolicyName = "ingestion-upload";

    public static IServiceCollection AddHemouSecurityHardening(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<SecurityOptions>()
            .Bind(configuration.GetSection(SecurityOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                var retryAfterSeconds = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                    ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                    : 60;

                context.HttpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await Results.Problem(
                    title: "Too Many Requests",
                    detail: "Rate limit exceeded. Please retry later.",
                    statusCode: StatusCodes.Status429TooManyRequests).ExecuteAsync(context.HttpContext);
            };

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(httpContext =>
            {
                if (httpContext.GetEndpoint()?.Metadata.GetMetadata<DisableRateLimitingAttribute>() is not null)
                    return RateLimitPartition.GetNoLimiter("rate-limit-disabled");

                var rl = httpContext.RequestServices.GetRequiredService<IOptions<SecurityOptions>>().Value.RateLimit;
                var key = ResolvePartitionKey(httpContext);
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = rl.ApiRequestsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
            });

            options.AddPolicy(ChatPolicyName, httpContext =>
            {
                var rl = httpContext.RequestServices.GetRequiredService<IOptions<SecurityOptions>>().Value.RateLimit;
                var key = $"chat:{ResolvePartitionKey(httpContext)}";
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = rl.ChatRequestsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
            });

            options.AddPolicy(UploadPolicyName, httpContext =>
            {
                var rl = httpContext.RequestServices.GetRequiredService<IOptions<SecurityOptions>>().Value.RateLimit;
                var key = $"upload:{ResolvePartitionKey(httpContext)}";
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = rl.UploadRequestsPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                });
            });
        });

        return services;
    }

    private static string ResolvePartitionKey(HttpContext httpContext)
    {
        var userId = httpContext.User?.FindFirstValue("sub")
            ?? httpContext.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        var ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return string.IsNullOrWhiteSpace(userId) ? $"ip:{ip}" : $"user:{userId}:ip:{ip}";
    }
}

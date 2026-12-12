using System.Net;
using Hemou.Api.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Hemou.Security.Tests;

public sealed class SecurityHeadersAndRateLimitTests
{
    [Fact]
    public async Task SecurityHeaders_AndRateLimitBurst_EnforcesHeadersAndReturns429WithRetryAfter()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:Security:EnableHsts"] = "true",
                ["Hemou:Security:RateLimit:ChatRequestsPerMinute"] = "2",
                ["Hemou:Security:RateLimit:UploadRequestsPerMinute"] = "2",
                ["Hemou:Security:RateLimit:ApiRequestsPerMinute"] = "100"
            })
            .Build();

        using var host = await new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.UseEnvironment(Environments.Production);
                webBuilder.ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddHemouSecurityHardening(config);
                });
                webBuilder.Configure(app =>
                {
                    app.UseMiddleware<SecurityHeadersMiddleware>();
                    app.UseRouting();
                    app.UseRateLimiter();
                    app.UseEndpoints(endpoints =>
                    {
                        endpoints.MapPost("/api/chat/stream", () => Results.Ok("ok"))
                            .RequireRateLimiting(SecurityRateLimitingServiceRegistration.ChatPolicyName);
                        endpoints.MapPost("/api/ingestion/uploads", () => Results.Ok("ok"))
                            .RequireRateLimiting(SecurityRateLimitingServiceRegistration.UploadPolicyName);
                    });
                });
            })
            .StartAsync();

        var client = host.GetTestClient();

        var first = await client.PostAsync("/api/chat/stream", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True(first.Headers.Contains("Content-Security-Policy"));
        Assert.Equal("nosniff", first.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", first.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("strict-origin-when-cross-origin", first.Headers.GetValues("Referrer-Policy").Single());
        Assert.True(first.Headers.Contains("Permissions-Policy"));
        Assert.True(first.Headers.Contains("Strict-Transport-Security"));

        var second = await client.PostAsync("/api/chat/stream", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        var third = await client.PostAsync("/api/chat/stream", new StringContent("{}"));
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.True(third.Headers.Contains("Retry-After"));
    }
}

using System.Net;
using Hemou.Api.Tests.Fakes;

namespace Hemou.Api.Tests;

public sealed class CorsPolicyTests
{
    [Fact]
    public async Task Cors_DisallowedOrigin_ReceivesNoAccessControlAllowOriginHeader()
    {
        using var factory = new HemouApiFactory();
        using var client = factory.CreateClient();

        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        req.Headers.Add("Origin", "https://evil.example.com");

        using var resp = await client.SendAsync(req);
        Assert.False(resp.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Cors_AllowedOrigin_ReceivesExplicitOriginWithoutCredentials()
    {
        using var factory = new HemouApiFactory();
        using var client = factory.CreateClient();

        using var req = new HttpRequestMessage(HttpMethod.Options, "/api/health");
        req.Headers.Add("Origin", "http://localhost:4200");
        req.Headers.Add("Access-Control-Request-Method", "POST");
        req.Headers.Add("Access-Control-Request-Headers", "Authorization,Content-Type");

        using var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.NoContent, resp.StatusCode);
        Assert.Equal("http://localhost:4200", resp.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.False(resp.Headers.Contains("Access-Control-Allow-Credentials"));
    }
}

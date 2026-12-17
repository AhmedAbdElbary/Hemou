using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Hemou.Api.Tests.Fakes;

namespace Hemou.Api.Tests;

public sealed class IdentityOidcConfigEndpointTests
{
    [Fact]
    public async Task GetOidcConfig_IsAnonymous_SetsCacheControl_ReturnsPublicAuthority_AndContainsNoSecrets()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Auth:Authority", "https://internal-idp.example.internal/realms/hemou");
            b.UseSetting("Hemou:Auth:PublicAuthority", "https://login.example.com/realms/hemou");
            b.UseSetting("Hemou:Auth:BrowserClientId", "hemou-web-prod");
            b.UseSetting("Hemou:Ai:ApiKey", "super-secret-ai-key-do-not-expose");
            b.UseSetting("Hemou:Tools:TokenExchange:ClientSecret", "super-secret-oidc-client-secret");
        });
        using var client = factory.CreateClient();

        using var resp = await client.GetAsync("/api/identity/oidc-config");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("public, max-age=300", resp.Headers.CacheControl?.ToString());

        var body = await resp.Content.ReadAsStringAsync();
        Assert.DoesNotContain("super-secret", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", body, StringComparison.OrdinalIgnoreCase);

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var propertyNames = root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["authority", "clientId", "scope"], propertyNames);
        Assert.Equal("https://login.example.com/realms/hemou", root.GetProperty("authority").GetString());
        Assert.Equal("hemou-web-prod", root.GetProperty("clientId").GetString());
        Assert.Contains("openid", root.GetProperty("scope").GetString());
    }

    [Fact]
    public async Task GetOidcConfig_FallsBackToAuthority_WhenPublicAuthorityIsUnset()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Auth:Authority", "https://idp.example.com/realms/hemou");
            b.UseSetting("Hemou:Auth:PublicAuthority", string.Empty);
        });
        using var client = factory.CreateClient();

        using var resp = await client.GetAsync("/api/identity/oidc-config");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal("https://idp.example.com/realms/hemou", doc.RootElement.GetProperty("authority").GetString());
        Assert.Equal("hemou-web", doc.RootElement.GetProperty("clientId").GetString());
    }

    [Fact]
    public async Task GetOidcConfig_BypassesGlobalRateLimiter()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Auth:Authority", "https://idp.example.com/realms/hemou");
            b.UseSetting("Hemou:Security:RateLimit:ApiRequestsPerMinute", "2");
        });
        using var client = factory.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            using var resp = await client.GetAsync("/api/identity/oidc-config");
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }
    }

    [Fact]
    public async Task ProtectedEndpoint_AcceptsJwtIssuedByPublicAuthority_WhenPublicAuthorityDiffersFromAuthority()
    {
        const string internalAuthority = "https://internal-idp.example.internal/realms/hemou/";
        const string publicAuthority = "https://login.example.com/realms/hemou/";

        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Auth:Authority", internalAuthority);
            b.UseSetting("Hemou:Auth:PublicAuthority", publicAuthority);
            b.UseSetting("Hemou:Auth:ValidIssuers:0", string.Empty);
        });
        using var client = factory.CreateClient();

        // Browser token issued with normalized PublicAuthority issuer (without trailing slash)
        var publicToken = TestJwtTokenIssuer.IssueToken(
            "browser-user",
            ["Reader"],
            issuer: "https://login.example.com/realms/hemou");
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/me"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", publicToken);
            using var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        // Browser token issued with exact configured PublicAuthority issuer (preserving trailing slash)
        var publicExactToken = TestJwtTokenIssuer.IssueToken(
            "browser-user-slash",
            ["Reader"],
            issuer: publicAuthority);
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/me"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", publicExactToken);
            using var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        // Internal token issued with normalized Authority issuer
        var internalToken = TestJwtTokenIssuer.IssueToken(
            "internal-user",
            ["Reader"],
            issuer: "https://internal-idp.example.internal/realms/hemou");
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/me"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", internalToken);
            using var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        // Untrusted issuer must still be rejected
        var untrustedToken = TestJwtTokenIssuer.IssueToken(
            "evil-user",
            ["Admin"],
            issuer: "https://untrusted.example.com/realms/hemou");
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/me"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", untrustedToken);
            using var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }
    }
}

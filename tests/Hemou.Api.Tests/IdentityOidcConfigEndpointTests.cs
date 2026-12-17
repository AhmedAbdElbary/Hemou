using System.Net;
using System.Text.Json;
using Hemou.Api.Tests.Fakes;

namespace Hemou.Api.Tests;

public sealed class IdentityOidcConfigEndpointTests
{
    [Fact]
    public async Task GetOidcConfig_IsAnonymous_ReturnsPublicAuthorityWhenSet_AndContainsNoSecrets()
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
}

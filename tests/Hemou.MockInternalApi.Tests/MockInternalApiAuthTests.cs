using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Hemou.MockInternalApi.Tests;

public sealed class MockInternalApiAuthTests
{
    private const string Issuer = "https://hemou-test-idp.local/realms/hemou";
    private static readonly RSA TestRsa = RSA.Create(2048);
    private static readonly RsaSecurityKey TestKey = new(TestRsa) { KeyId = "mock-test-key-1" };

    [Fact]
    public async Task Endpoints_WithValidTokenAndScopes_Return200WithSeededData()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var token = IssueToken("engineer-1", "hemou-api", "assets:read workorders:read changerequests:read");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var assetResp = await client.GetAsync("/assets/P-101");
        Assert.Equal(HttpStatusCode.OK, assetResp.StatusCode);
        using var assetJson = JsonDocument.Parse(await assetResp.Content.ReadAsStringAsync());
        Assert.Equal("P-101", assetJson.RootElement.GetProperty("tag").GetString());

        using var woResp = await client.GetAsync("/work-orders?assetTag=P-101");
        Assert.Equal(HttpStatusCode.OK, woResp.StatusCode);
        using var woJson = JsonDocument.Parse(await woResp.Content.ReadAsStringAsync());
        Assert.True(woJson.RootElement.GetArrayLength() >= 2);

        using var crResp = await client.GetAsync("/change-requests/CR-501");
        Assert.Equal(HttpStatusCode.OK, crResp.StatusCode);
        using var crJson = JsonDocument.Parse(await crResp.Content.ReadAsStringAsync());
        Assert.Equal("CR-501", crJson.RootElement.GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("/assets/P-101")]
    [InlineData("/work-orders?assetTag=P-101")]
    [InlineData("/change-requests/CR-501")]
    public async Task Endpoints_WithMissingScope_Return403(string path)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var token = IssueToken("reader-1", "hemou-api", "openid profile");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Theory]
    [InlineData("/assets/P-101")]
    [InlineData("/work-orders?assetTag=P-101")]
    [InlineData("/change-requests/CR-501")]
    public async Task Endpoints_WithWrongAudience_Return401(string path)
    {
        using var factory = CreateFactory(["hemou-internal-api"]);
        using var client = factory.CreateClient();
        var token = IssueToken("engineer-1", "hemou-api", "assets:read workorders:read changerequests:read");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Theory]
    [InlineData("/assets/P-101")]
    [InlineData("/work-orders?assetTag=P-101")]
    [InlineData("/change-requests/CR-501")]
    public async Task Endpoints_WithoutToken_Return401(string path)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var resp = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Endpoints_WithExpiredToken_Return401()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        var token = IssueToken("engineer-1", "hemou-api", "assets:read", TimeSpan.FromMinutes(-10));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await client.GetAsync("/assets/P-101");
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Health_IsAnonymous()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        using var resp = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    [Fact]
    public async Task Endpoints_AcceptJwtIssuedByPublicAuthority_WhenPublicAuthorityDiffersFromAuthority()
    {
        const string internalAuthority = "https://internal-idp.example.internal/realms/hemou/";
        const string publicAuthority = "https://login.example.com/realms/hemou/";

        using var factory = CreateFactory(
            authority: internalAuthority,
            publicAuthority: publicAuthority,
            validIssuers: []);
        using var client = factory.CreateClient();

        var publicToken = IssueToken(
            "engineer-public",
            "hemou-api",
            "assets:read",
            issuer: "https://login.example.com/realms/hemou");
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/assets/P-101"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", publicToken);
            using var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        var publicExactToken = IssueToken(
            "engineer-public-slash",
            "hemou-api",
            "assets:read",
            issuer: publicAuthority);
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/assets/P-101"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", publicExactToken);
            using var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        var untrustedToken = IssueToken(
            "evil-user",
            "hemou-api",
            "assets:read",
            issuer: "https://untrusted.example.com/realms/hemou");
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/assets/P-101"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", untrustedToken);
            using var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }
    }

    private static WebApplicationFactory<MockInternalApiMarker> CreateFactory(
        string[]? validAudiences = null,
        string? authority = null,
        string? publicAuthority = null,
        string[]? validIssuers = null) =>
        new WebApplicationFactory<MockInternalApiMarker>().WithWebHostBuilder(b =>
        {
            var audiences = validAudiences ?? ["hemou-api", "hemou-internal-api"];
            var issuers = validIssuers ?? [Issuer];
            b.UseEnvironment("Production");
            b.UseSetting("MockInternalApi:Auth:Authority", authority ?? string.Empty);
            b.UseSetting("MockInternalApi:Auth:PublicAuthority", publicAuthority ?? string.Empty);
            b.UseSetting("MockInternalApi:Auth:RequireHttpsMetadata", "false");
            b.UseSetting("MockInternalApi:Auth:ClockSkewSeconds", "5");
            b.ConfigureAppConfiguration((_, cfg) =>
            {
                var fallback = audiences.Length > 0 ? audiences[0] : string.Empty;
                var dict = new Dictionary<string, string?>
                {
                    ["MockInternalApi:Auth:ValidAudiences:0"] = fallback,
                    ["MockInternalApi:Auth:ValidAudiences:1"] = audiences.Length > 1 ? audiences[1] : fallback
                };
                for (var i = 0; i < issuers.Length; i++)
                    dict[$"MockInternalApi:Auth:ValidIssuers:{i}"] = issuers[i];
                cfg.AddInMemoryCollection(dict);
            });
            b.ConfigureServices(services =>
            {
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.Authority = null;
                    options.Configuration = new OpenIdConnectConfiguration();
                    options.TokenValidationParameters.IssuerSigningKey = TestKey;
                });
            });
        });

    private static string IssueToken(
        string sub,
        string audience,
        string scope,
        TimeSpan? lifetime = null,
        string? issuer = null)
    {
        var now = DateTime.UtcNow;
        var effectiveLifetime = lifetime ?? TimeSpan.FromMinutes(15);
        var notBefore = effectiveLifetime < TimeSpan.Zero ? now.AddMinutes(-30) : now.AddMinutes(-1);
        var expires = now.Add(effectiveLifetime);

        var token = new JwtSecurityToken(
            issuer: issuer ?? Issuer,
            audience: audience,
            claims:
            [
                new Claim("sub", sub),
                new Claim("scope", scope)
            ],
            notBefore: notBefore,
            expires: expires,
            signingCredentials: new SigningCredentials(TestKey, SecurityAlgorithms.RsaSha256));

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Hemou.MockInternalApi.Tests;

public sealed class MockInternalApiWriteTests : IDisposable
{
    private const string Issuer = "https://hemou-test-idp.local/realms/hemou";
    private static readonly RSA TestRsa = RSA.Create(2048);
    private static readonly RsaSecurityKey TestKey = new(TestRsa) { KeyId = "mock-write-test-key" };

    private readonly string _dbPath = Path.Combine(
        Path.GetTempPath(),
        $"hemou-mock-write-tests-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        TryDelete(_dbPath);
        TryDelete($"{_dbPath}-wal");
        TryDelete($"{_dbPath}-shm");
    }

    [Fact]
    public async Task GetEndpoints_ReturnETagHeader()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            IssueToken("engineer-1", "assets:read workorders:read changerequests:read"));

        using var assetResp = await client.GetAsync("/assets/P-101");
        Assert.Equal(HttpStatusCode.OK, assetResp.StatusCode);
        Assert.Equal("\"v1\"", assetResp.Headers.ETag?.Tag);

        using var woResp = await client.GetAsync("/work-orders/WO-1001");
        Assert.Equal(HttpStatusCode.OK, woResp.StatusCode);
        Assert.Equal("\"v1\"", woResp.Headers.ETag?.Tag);

        using var crResp = await client.GetAsync("/change-requests/CR-501");
        Assert.Equal(HttpStatusCode.OK, crResp.StatusCode);
        Assert.Equal("\"v1\"", crResp.Headers.ETag?.Tag);
    }

    [Fact]
    public async Task WriteEndpoints_WithoutWriteScope_Return403()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            IssueToken("engineer-1", "assets:read workorders:read changerequests:read"));

        using var postReq = new HttpRequestMessage(HttpMethod.Post, "/change-requests")
        {
            Content = new StringContent("""{"assetTag":"P-101","title":"Test","summary":"Test"}""", Encoding.UTF8, "application/json")
        };
        postReq.Headers.Add("Idempotency-Key", "k-unauth-1");
        using var postResp = await client.SendAsync(postReq);
        Assert.Equal(HttpStatusCode.Forbidden, postResp.StatusCode);

        using var patchReq = new HttpRequestMessage(HttpMethod.Patch, "/work-orders/WO-1001")
        {
            Content = new StringContent("""{"priority":"Critical"}""", Encoding.UTF8, "application/json")
        };
        patchReq.Headers.Add("Idempotency-Key", "k-unauth-2");
        patchReq.Headers.Add("If-Match", "\"v1\"");
        using var patchResp = await client.SendAsync(patchReq);
        Assert.Equal(HttpStatusCode.Forbidden, patchResp.StatusCode);
    }

    [Fact]
    public async Task PatchWorkOrder_MissingOrStaleIfMatch_Returns428And412()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            IssueToken("approver-1", "workorders:read workorders:write"));

        using var missingIfMatch = new HttpRequestMessage(HttpMethod.Patch, "/work-orders/WO-1001")
        {
            Content = new StringContent("""{"priority":"Critical"}""", Encoding.UTF8, "application/json")
        };
        missingIfMatch.Headers.Add("Idempotency-Key", "k-missing-ifmatch");
        using var missingResp = await client.SendAsync(missingIfMatch);
        Assert.Equal(HttpStatusCode.PreconditionRequired, missingResp.StatusCode);

        using var staleIfMatch = new HttpRequestMessage(HttpMethod.Patch, "/work-orders/WO-1001")
        {
            Content = new StringContent("""{"priority":"Critical"}""", Encoding.UTF8, "application/json")
        };
        staleIfMatch.Headers.Add("Idempotency-Key", "k-stale-ifmatch");
        staleIfMatch.Headers.Add("If-Match", "\"v999\"");
        using var staleResp = await client.SendAsync(staleIfMatch);
        Assert.Equal(HttpStatusCode.PreconditionFailed, staleResp.StatusCode);
    }

    [Fact]
    public async Task CreateChangeRequest_IdempotentReplay_ReturnsOriginalResponse_AndConflictReturns422()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            IssueToken("approver-1", "changerequests:read changerequests:write"));

        const string key = "idem-cr-100";
        const string payload = """{"assetTag":"P-101","title":"SP-200 sec 4.2","summary":"Raise CR for SP-200"}""";

        using var req1 = new HttpRequestMessage(HttpMethod.Post, "/change-requests")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        req1.Headers.Add("Idempotency-Key", key);
        using var resp1 = await client.SendAsync(req1);
        Assert.Equal(HttpStatusCode.Created, resp1.StatusCode);
        var body1 = await resp1.Content.ReadAsStringAsync();

        // Replay with identical key and payload
        using var req2 = new HttpRequestMessage(HttpMethod.Post, "/change-requests")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        req2.Headers.Add("Idempotency-Key", key);
        using var resp2 = await client.SendAsync(req2);
        Assert.Equal(HttpStatusCode.Created, resp2.StatusCode);
        var body2 = await resp2.Content.ReadAsStringAsync();
        Assert.Equal(body1, body2);

        // Reuse key with different payload -> 422
        using var conflictReq = new HttpRequestMessage(HttpMethod.Post, "/change-requests")
        {
            Content = new StringContent("""{"assetTag":"P-101","title":"Different title","summary":"Different"}""", Encoding.UTF8, "application/json")
        };
        conflictReq.Headers.Add("Idempotency-Key", key);
        using var conflictResp = await client.SendAsync(conflictReq);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, conflictResp.StatusCode);
    }

    [Fact]
    public async Task MutationsAndIdempotency_SurviveMockApiRestart_OverSameSqliteDatabase()
    {
        const string createKey = "idem-restart-cr-1";
        const string createPayload = """{"assetTag":"P-101","title":"Restart-safe CR","summary":"Persisted in SQLite"}""";
        string createdId;
        string createdBody;

        using (var factory1 = CreateFactory())
        {
            using var client1 = factory1.CreateClient();
            client1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                IssueToken("approver-1", "changerequests:read changerequests:write workorders:read workorders:write"));

            using var createReq = new HttpRequestMessage(HttpMethod.Post, "/change-requests")
            {
                Content = new StringContent(createPayload, Encoding.UTF8, "application/json")
            };
            createReq.Headers.Add("Idempotency-Key", createKey);
            using var createResp = await client1.SendAsync(createReq);
            Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
            createdBody = await createResp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(createdBody);
            createdId = doc.RootElement.GetProperty("id").GetString()!;

            using var patchReq = new HttpRequestMessage(HttpMethod.Patch, "/work-orders/WO-1001")
            {
                Content = new StringContent("""{"priority":"Critical"}""", Encoding.UTF8, "application/json")
            };
            patchReq.Headers.Add("Idempotency-Key", "idem-restart-wo-1");
            patchReq.Headers.Add("If-Match", "\"v1\"");
            using var patchResp = await client1.SendAsync(patchReq);
            Assert.Equal(HttpStatusCode.OK, patchResp.StatusCode);
            Assert.Equal("\"v2\"", patchResp.Headers.ETag?.Tag);
        }

        // New WebApplicationFactory simulating process restart over same SQLite DB file
        using (var factory2 = CreateFactory())
        {
            using var client2 = factory2.CreateClient();
            client2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                IssueToken("approver-1", "changerequests:read changerequests:write workorders:read workorders:write"));

            using var getCr = await client2.GetAsync($"/change-requests/{createdId}");
            Assert.Equal(HttpStatusCode.OK, getCr.StatusCode);

            using var getWo = await client2.GetAsync("/work-orders/WO-1001");
            Assert.Equal(HttpStatusCode.OK, getWo.StatusCode);
            Assert.Equal("\"v2\"", getWo.Headers.ETag?.Tag);
            using var woDoc = JsonDocument.Parse(await getWo.Content.ReadAsStringAsync());
            Assert.Equal("Critical", woDoc.RootElement.GetProperty("priority").GetString());

            // Idempotency replay after restart returns original created resource without duplicating
            using var replayReq = new HttpRequestMessage(HttpMethod.Post, "/change-requests")
            {
                Content = new StringContent(createPayload, Encoding.UTF8, "application/json")
            };
            replayReq.Headers.Add("Idempotency-Key", createKey);
            using var replayResp = await client2.SendAsync(replayReq);
            Assert.Equal(HttpStatusCode.Created, replayResp.StatusCode);
            Assert.Equal(createdBody, await replayResp.Content.ReadAsStringAsync());
        }
    }

    private WebApplicationFactory<MockInternalApiMarker> CreateFactory()
    {
        return new WebApplicationFactory<MockInternalApiMarker>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureAppConfiguration((_, cfg) =>
                {
                    cfg.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["MockInternalApi:Auth:Authority"] = Issuer,
                        ["MockInternalApi:Auth:ValidIssuers:0"] = Issuer,
                        ["MockInternalApi:Auth:ValidAudiences:0"] = "hemou-api",
                        ["MockInternalApi:Auth:RequireHttpsMetadata"] = "false",
                        ["MockInternalApi:Storage:DatabasePath"] = _dbPath
                    });
                });
                builder.ConfigureServices(services =>
                {
                    services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                    {
                        options.Configuration = new OpenIdConnectConfiguration
                        {
                            Issuer = Issuer,
                            SigningKeys = { TestKey }
                        };
                        options.TokenValidationParameters.IssuerSigningKey = TestKey;
                    });
                });
            });
    }

    private static string IssueToken(string subject, string scope)
    {
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var credentials = new SigningCredentials(TestKey, SecurityAlgorithms.RsaSha256);
        var now = DateTime.UtcNow;

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: "hemou-api",
            claims:
            [
                new Claim("sub", subject),
                new Claim("scope", scope)
            ],
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(10),
            signingCredentials: credentials);

        return handler.WriteToken(token);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
    }
}

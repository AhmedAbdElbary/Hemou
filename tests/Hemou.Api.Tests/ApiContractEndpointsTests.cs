using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Hemou.Api.Tests.Fakes;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Npgsql;

namespace Hemou.Api.Tests;

[Collection(ApiPostgresCollection.Name)]
public sealed class ApiContractEndpointsTests(ApiPostgresFixture postgres) : IDisposable
{
    private const string OpenApiSpec = """
        openapi: 3.0.3
        info: { title: Orders, version: '1.0.0' }
        security:
          - bearer: [orders.read]
        components:
          securitySchemes:
            bearer: { type: http, scheme: bearer, bearerFormat: JWT }
        paths:
          /api/v1/orders/{id}:
            get:
              operationId: getOrder
              parameters:
                - { name: id, in: path, required: true, schema: { type: string } }
              responses:
                '200':
                  description: ok
                  content:
                    application/json:
                      schema:
                        type: object
                        properties:
                          id: { type: string }
          /health:
            get:
              operationId: health
              security: []
              responses:
                '200': { description: ok }
        """;

    private const string AsyncApiSpec = """
        asyncapi: 3.0.0
        info:
          title: Order events
          version: 1.0.0
        channels:
          orderCreated:
            address: order.created
        operations:
          publishOrderCreated:
            action: send
            channel:
              $ref: '#/channels/orderCreated'
        """;

    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-api-contracts-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task ContractEndpoints_FilterByAcl_Return404ForUnauthorized_AndSerializeEffectiveAuth()
    {
        var dbName = $"hemou_api_contracts_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{dbName}\";");
        }
        var connString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = dbName }.ConnectionString;

        var workRepo = Path.Combine(_tempRoot, "work");
        var bareRepo = Path.Combine(_tempRoot, "remote.git");
        Directory.CreateDirectory(Path.Combine(workRepo, "events"));
        Directory.CreateDirectory(bareRepo);
        RunGit(bareRepo, "init --bare --initial-branch=main");
        RunGit(workRepo, "init --initial-branch=main");
        RunGit(workRepo, "config user.email test@hemou.local");
        RunGit(workRepo, "config user.name Test");
        await File.WriteAllTextAsync(Path.Combine(workRepo, "openapi.yaml"), OpenApiSpec);
        await File.WriteAllTextAsync(Path.Combine(workRepo, "events", "orders.yaml"), AsyncApiSpec);
        RunGit(workRepo, "add -A");
        RunGit(workRepo, "commit -m contracts");
        RunGit(workRepo, $"remote add origin \"{bareRepo}\"");
        RunGit(workRepo, "push origin main");

        var fakeEmbed = new FakeEmbeddingGenerator
        {
            GenerateHandler = (values, options, _) =>
            {
                var dims = string.Equals(options?.ModelId, "nomic-embed-text", StringComparison.Ordinal) ? 768 : 1024;
                var list = values.Select(_ =>
                {
                    var vec = new float[dims];
                    vec[0] = 1.0f;
                    return new Embedding<float>(vec);
                }).ToList();
                return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(list));
            }
        };

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Hemou", connString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            builder.UseSetting("Hemou:Ingestion:EnableWorker", "false");
            builder.UseSetting("Hemou:Auth:Authority", string.Empty);
            builder.UseSetting("Hemou:Auth:Audience", TestJwtTokenIssuer.Audience);
            builder.UseSetting("Hemou:Auth:ValidIssuers:0", TestJwtTokenIssuer.Issuer);
            builder.UseSetting("Hemou:Auth:RequireHttpsMetadata", "false");
            builder.UseSetting("Hemou:Auth:ClockSkewSeconds", "5");
            builder.UseSetting("Hemou:CodeKnowledge:WorkspaceRoot", Path.Combine(_tempRoot, "ws"));
            builder.UseSetting("Hemou:CodeKnowledge:SnapshotRoot", Path.Combine(_tempRoot, "snaps"));
            builder.UseSetting("Hemou:CodeKnowledge:Repositories:0:Name", "order-service");
            builder.UseSetting("Hemou:CodeKnowledge:Repositories:0:RemoteUrl", new Uri(bareRepo).AbsoluteUri);
            builder.UseSetting("Hemou:CodeKnowledge:Repositories:0:Branch", "main");
            builder.UseSetting("Hemou:CodeKnowledge:Repositories:0:AllowedPrincipals:0", "group:dev");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IChatClient>();
                services.RemoveAll<IEmbeddingGenerator<string, Embedding<float>>>();
                services.AddSingleton<IChatClient>(new FakeChatClient());
                services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(fakeEmbed);
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.Authority = null;
                    options.Configuration = new OpenIdConnectConfiguration();
                    options.TokenValidationParameters.IssuerSigningKey = TestJwtTokenIssuer.SecurityKey;
                });
            });
        });

        using var anonymousClient = factory.CreateClient();
        using var adminClient = CreateClient(factory, "admin-1", ["Admin"], ["dev"]);
        using var devClient = CreateClient(factory, "dev-1", ["Reader"], ["dev"]);
        using var outsiderClient = CreateClient(factory, "outsider-1", ["Reader"]);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymousClient.GetAsync("/api/contracts")).StatusCode);

        var sync = await adminClient.PostAsync("/api/code/repositories/order-service/sync", content: null);
        Assert.Equal(HttpStatusCode.OK, sync.StatusCode);

        // List is ACL-filtered and supports kind/path filters with paging metadata.
        var devList = await devClient.GetFromJsonAsync<JsonElement>("/api/contracts");
        Assert.Equal(2, devList.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, devList.GetProperty("page").GetInt32());
        Assert.Equal(20, devList.GetProperty("pageSize").GetInt32());
        var items = devList.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(["events/orders.yaml", "openapi.yaml"], items.Select(i => i.GetProperty("relativePath").GetString()));

        var openApiItem = items.Single(i => i.GetProperty("contractKind").GetString() == "OpenApi");
        Assert.Equal("order-service", openApiItem.GetProperty("sourceName").GetString());
        Assert.Equal("Orders", openApiItem.GetProperty("title").GetString());
        Assert.Equal(2, openApiItem.GetProperty("operationCount").GetInt32());
        Assert.False(openApiItem.TryGetProperty("allowedPrincipals", out _));

        var asyncOnly = await devClient.GetFromJsonAsync<JsonElement>("/api/contracts?kind=asyncapi&path=EVENTS/");
        var asyncItem = Assert.Single(asyncOnly.GetProperty("items").EnumerateArray());
        Assert.Equal("AsyncApi", asyncItem.GetProperty("contractKind").GetString());

        var pagedList = await devClient.GetFromJsonAsync<JsonElement>("/api/contracts?page=2&pageSize=1");
        Assert.Equal(2, pagedList.GetProperty("totalCount").GetInt32());
        Assert.Equal("openapi.yaml", Assert.Single(pagedList.GetProperty("items").EnumerateArray()).GetProperty("relativePath").GetString());

        var outsiderList = await outsiderClient.GetFromJsonAsync<JsonElement>("/api/contracts");
        Assert.Equal(0, outsiderList.GetProperty("totalCount").GetInt32());
        Assert.Empty(outsiderList.GetProperty("items").EnumerateArray());

        // Detail: unauthorized and unknown ids are both 404.
        var openApiId = openApiItem.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NotFound, (await outsiderClient.GetAsync($"/api/contracts/{openApiId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await devClient.GetAsync($"/api/contracts/{Guid.NewGuid()}")).StatusCode);

        var detail = await devClient.GetFromJsonAsync<JsonElement>($"/api/contracts/{openApiId}");
        Assert.Equal("openapi.yaml", detail.GetProperty("relativePath").GetString());
        Assert.Matches("^[0-9a-f]{64}$", detail.GetProperty("dependencyFingerprint").GetString()!);
        var scheme = Assert.Single(detail.GetProperty("securitySchemes").EnumerateArray());
        Assert.Equal("bearer", scheme.GetProperty("name").GetString());

        var operations = detail.GetProperty("operations").EnumerateArray()
            .ToDictionary(o => o.GetProperty("identifier").GetString()!);
        var getOrder = operations["getOrder"];
        Assert.Equal("HttpEndpoint", getOrder.GetProperty("operationKind").GetString());
        Assert.Equal("/api/v1/orders/{id}", getOrder.GetProperty("pathOrTopic").GetString());
        Assert.Equal(JsonValueKind.Object, getOrder.GetProperty("responseSchema").ValueKind);
        var auth = getOrder.GetProperty("effectiveAuth");
        Assert.Equal("requirements", auth.GetProperty("kind").GetString());
        var requirement = Assert.Single(Assert.Single(auth.GetProperty("alternatives").EnumerateArray()).EnumerateArray());
        Assert.Equal("bearer", requirement.GetProperty("scheme").GetString());
        Assert.Equal(["orders.read"], requirement.GetProperty("scopes").EnumerateArray().Select(s => s.GetString()));
        Assert.Equal("anonymous", operations["health"].GetProperty("effectiveAuth").GetProperty("kind").GetString());

        var asyncDetail = await devClient.GetFromJsonAsync<JsonElement>($"/api/contracts/{asyncItem.GetProperty("id").GetGuid()}");
        var publish = asyncDetail.GetProperty("operations").EnumerateArray()
            .Single(o => o.GetProperty("identifier").GetString() == "publishOrderCreated");
        Assert.Equal("order.created", publish.GetProperty("pathOrTopic").GetString());
        Assert.Equal("""{"kind":"unknown"}""", publish.GetProperty("effectiveAuth").GetRawText());
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory, string subject, string[] roles, string[]? groups = null)
    {
        var client = factory.CreateClient();
        var token = TestJwtTokenIssuer.IssueToken(subject, roles, groups);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static string RunGit(string workingDir, string args)
    {
        var psi = new ProcessStartInfo("git", args)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var proc = Process.Start(psi)!;
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"git {args} failed: {stderr}");
        return stdout;
    }
}

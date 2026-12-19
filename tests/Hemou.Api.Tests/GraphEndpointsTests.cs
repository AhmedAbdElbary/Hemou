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
public sealed class GraphEndpointsTests(ApiPostgresFixture postgres) : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-api-graph-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(_tempRoot, "*", SearchOption.AllDirectories))
                    File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(_tempRoot, recursive: true);
            }
            catch
            {
            }
        }
    }

    [Fact]
    public async Task GraphEndpoints_EnforceAuthAndAcl_ValidateInput_AndClampDepth()
    {
        var dbName = $"hemou_api_graph_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{dbName}\";");
        }
        var connString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = dbName }.ConnectionString;

        var workRepo = Path.Combine(_tempRoot, "work");
        var bareRepo = Path.Combine(_tempRoot, "remote.git");
        CopyDirectory(Path.Combine(SamplesRoot(), "order-service"), workRepo);
        Directory.CreateDirectory(bareRepo);
        RunGit(bareRepo, "init --bare --initial-branch=main");
        RunGit(workRepo, "init --initial-branch=main");
        RunGit(workRepo, "config user.email test@hemou.local");
        RunGit(workRepo, "config user.name Test");
        RunGit(workRepo, "config core.autocrlf false");
        RunGit(workRepo, "add -A");
        RunGit(workRepo, "commit -m samples");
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
        using var noRoleClient = CreateClient(factory, "norole-1", [], ["dev"]);

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymousClient.GetAsync("/api/graph/limits")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymousClient.GetAsync("/api/graph/nodes?q=order")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await noRoleClient.GetAsync("/api/graph/limits")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await noRoleClient.GetAsync($"/api/graph/nodes/{Guid.NewGuid()}/impact")).StatusCode);

        var sync = await adminClient.PostAsync("/api/code/repositories/order-service/sync", content: null);
        Assert.Equal(HttpStatusCode.OK, sync.StatusCode);

        var limits = await devClient.GetFromJsonAsync<JsonElement>("/api/graph/limits");
        Assert.Equal("""{"maxDepth":4,"maxNodes":200,"maxEdges":500}""", limits.GetRawText());

        Assert.Equal(HttpStatusCode.BadRequest, (await devClient.GetAsync("/api/graph/nodes")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await devClient.GetAsync("/api/graph/nodes?q=order&limit=0")).StatusCode);

        var nodes = await devClient.GetFromJsonAsync<JsonElement>("/api/graph/nodes?q=order.placed&limit=5");
        var channel = nodes.EnumerateArray().Single(n => n.GetProperty("kind").GetString() == "Channel");
        Assert.Equal("channel:amqp:rabbitmq.shop.internal/order.placed", channel.GetProperty("canonicalKey").GetString());
        Assert.Equal(
            ["canonicalKey", "confidence", "displayName", "id", "kind", "provenance"],
            channel.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.Empty((await outsiderClient.GetFromJsonAsync<JsonElement>("/api/graph/nodes?q=order.placed")).EnumerateArray());

        var channelId = channel.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await devClient.GetAsync($"/api/graph/nodes/{channelId}/impact?direction=sideways")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await devClient.GetAsync($"/api/graph/nodes/{channelId}/impact?depth=0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await devClient.GetAsync($"/api/graph/nodes/{Guid.NewGuid()}/impact")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await outsiderClient.GetAsync($"/api/graph/nodes/{channelId}/impact")).StatusCode);

        var impact = await devClient.GetFromJsonAsync<JsonElement>($"/api/graph/nodes/{channelId}/impact?direction=Upstream&depth=99");
        Assert.Equal("upstream", impact.GetProperty("direction").GetString());
        Assert.Equal(99, impact.GetProperty("requestedDepth").GetInt32());
        Assert.Equal(4, impact.GetProperty("appliedDepth").GetInt32());
        Assert.Equal(4, impact.GetProperty("maxDepth").GetInt32());
        Assert.Equal(channelId, impact.GetProperty("start").GetProperty("id").GetGuid());
        Assert.Contains(
            impact.GetProperty("nodes").EnumerateArray(),
            n => n.GetProperty("canonicalKey").GetString() == "service:local/order-service");
        var edge = impact.GetProperty("edges").EnumerateArray().First();
        var locator = edge.GetProperty("evidence");
        Assert.Equal("order-service", locator.GetProperty("repository").GetString());
        Assert.Matches("^[0-9a-f]{40}$", locator.GetProperty("commitSha").GetString()!);

        var edgeId = edge.GetProperty("id").GetGuid();
        var evidence = await devClient.GetFromJsonAsync<JsonElement>($"/api/graph/edges/{edgeId}/evidence");
        Assert.False(evidence.GetProperty("stale").GetBoolean());
        Assert.False(string.IsNullOrEmpty(evidence.GetProperty("snippet").GetString()));
        Assert.Equal(edgeId, evidence.GetProperty("edge").GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await outsiderClient.GetAsync($"/api/graph/edges/{edgeId}/evidence")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await devClient.GetAsync($"/api/graph/edges/{Guid.NewGuid()}/evidence")).StatusCode);
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory, string subject, string[] roles, string[]? groups = null)
    {
        var client = factory.CreateClient();
        var token = TestJwtTokenIssuer.IssueToken(subject, roles, groups);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    private static string SamplesRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "samples", "repos");
            if (Directory.Exists(candidate))
                return candidate;
        }

        throw new DirectoryNotFoundException("samples/repos not found above the test output directory.");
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

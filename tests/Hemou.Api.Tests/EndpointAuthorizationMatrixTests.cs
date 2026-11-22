using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Domain.Conversation;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Persistence;
using Hemou.SharedKernel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Api.Tests;

[Collection(ApiPostgresCollection.Name)]
public sealed class EndpointAuthorizationMatrixTests(ApiPostgresFixture postgres) : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-matrix-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    public static IEnumerable<object[]> AllProtectedRoutes()
    {
        var id = Guid.NewGuid();
        yield return ["GET", "/api/me"];
        yield return ["GET", "/api/knowledge/documents"];
        yield return ["GET", $"/api/knowledge/documents/{id}"];
        yield return ["GET", $"/api/knowledge/documents/{id}/chunks"];
        yield return ["GET", $"/api/knowledge/documents/{id}/preview"];
        yield return ["GET", $"/api/knowledge/documents/{id}/download"];
        yield return ["POST", "/api/knowledge/documents/reprocess"];
        yield return ["PUT", $"/api/knowledge/documents/{id}/acl"];
        yield return ["GET", "/api/review/items"];
        yield return ["POST", $"/api/review/items/{id}/decision"];
        yield return ["POST", "/api/ingestion/uploads"];
        yield return ["POST", "/api/ingestion/jobs"];
        yield return ["GET", "/api/ingestion/jobs"];
        yield return ["GET", $"/api/ingestion/jobs/{id}"];
        yield return ["POST", "/api/chat/stream"];
        yield return ["GET", "/api/chat/conversations"];
        yield return ["GET", $"/api/chat/conversations/{id}"];
        yield return ["PATCH", $"/api/chat/conversations/{id}"];
        yield return ["DELETE", $"/api/chat/conversations/{id}"];
    }

    [Theory]
    [MemberData(nameof(AllProtectedRoutes))]
    public async Task ProtectedRoutes_WithoutToken_Return401(string method, string path)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureMatrixFactory(baseFactory);
        using var client = factory.CreateClient();

        using var req = BuildRequest(method, path);
        using var resp = await client.SendAsync(req);

        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Theory]
    [MemberData(nameof(AllProtectedRoutes))]
    public async Task ProtectedRoutes_WithExpiredToken_Return401(string method, string path)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureMatrixFactory(baseFactory);
        using var client = factory.CreateClient();
        var expiredToken = TestJwtTokenIssuer.IssueToken(
            "admin-expired",
            ["Admin"],
            lifetime: TimeSpan.FromMinutes(-10));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", expiredToken);

        using var req = BuildRequest(method, path);
        using var resp = await client.SendAsync(req);

        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Theory]
    [MemberData(nameof(AllProtectedRoutes))]
    public async Task ProtectedRoutes_WithWrongAudience_Return401(string method, string path)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureMatrixFactory(baseFactory);
        using var client = factory.CreateClient();
        var wrongAudToken = TestJwtTokenIssuer.IssueToken(
            "admin-wrong-aud",
            ["Admin"],
            audience: "hemou-internal-api");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", wrongAudToken);

        using var req = BuildRequest(method, path);
        using var resp = await client.SendAsync(req);

        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Theory]
    [InlineData("POST", "/api/knowledge/documents/reprocess")]
    [InlineData("PUT", "/api/knowledge/documents/00000000-0000-0000-0000-000000000001/acl")]
    [InlineData("GET", "/api/review/items")]
    [InlineData("POST", "/api/review/items/00000000-0000-0000-0000-000000000001/decision")]
    [InlineData("POST", "/api/ingestion/uploads")]
    [InlineData("POST", "/api/ingestion/jobs")]
    [InlineData("GET", "/api/ingestion/jobs")]
    public async Task PrivilegedRoutes_WithReaderRole_Return403(string method, string path)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureMatrixFactory(baseFactory);
        using var client = CreateClientWithToken(factory, "reader-1", ["Reader"], ["operations"]);

        using var req = BuildRequest(method, path);
        using var resp = await client.SendAsync(req);

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task HealthRoutes_AreAnonymous()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureMatrixFactory(baseFactory);
        using var client = factory.CreateClient();

        using var healthResp = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);

        using var aiHealthResp = await client.GetAsync("/api/health/ai");
        Assert.Equal(HttpStatusCode.OK, aiHealthResp.StatusCode);
    }

    [Fact]
    public async Task GetMe_ReturnsCallerClaimsAndPrincipals()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureMatrixFactory(baseFactory);
        using var client = CreateClientWithToken(
            factory,
            "sub-combo-1",
            ["Reader", "DocumentController"],
            ["engineering"]);

        using var resp = await client.GetAsync("/api/me");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        using var json = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal("sub-combo-1", json.RootElement.GetProperty("subject").GetString());
        var principals = json.RootElement.GetProperty("principals").EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.Equal("user:sub-combo-1", principals[0]);
        Assert.Contains("group:engineering", principals);
        Assert.Contains("role:Reader", principals);
        Assert.Contains("role:DocumentController", principals);
    }

    [Fact]
    public async Task AdminWithoutDocumentAcl_Gets404OnContentReads_UntilExplicitAclOverride()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureMatrixFactory(baseFactory);

        var docId = await SeedRestrictedDocumentAsync(factory, ["group:restricted-docs"]);

        // Admin without group:restricted-docs cannot read document content (404)
        using var adminClient = CreateClientWithToken(factory, "admin-sub", ["Admin"], ["operations"]);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/knowledge/documents/{docId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/knowledge/documents/{docId}/chunks")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/knowledge/documents/{docId}/preview")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync($"/api/knowledge/documents/{docId}/download")).StatusCode);

        // Non-Admin cannot override ACL (403)
        using var docCtrlClient = CreateClientWithToken(factory, "docctrl-sub", ["DocumentController"], ["engineering"]);
        using var forbiddenAcl = await docCtrlClient.PutAsJsonAsync(
            $"/api/knowledge/documents/{docId}/acl",
            new { allowedPrincipals = new[] { "user:docctrl-sub" } });
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenAcl.StatusCode);

        // Admin applies explicit ACL override (204)
        using var overrideResp = await adminClient.PutAsJsonAsync(
            $"/api/knowledge/documents/{docId}/acl",
            new { allowedPrincipals = new[] { "user:admin-sub", "group:restricted-docs" } });
        Assert.Equal(HttpStatusCode.NoContent, overrideResp.StatusCode);

        // Now Admin can read the document and chunks
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync($"/api/knowledge/documents/{docId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync($"/api/knowledge/documents/{docId}/chunks")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync($"/api/knowledge/documents/{docId}/download")).StatusCode);
    }

    public static IEnumerable<object[]> FiveRoleRouteMatrix()
    {
        var id = Guid.Empty;
        var allRoles = new[] { "Reader", "Engineer", "DocumentController", "Approver", "Admin" };
        var docCtrlOrAdmin = new HashSet<string>(StringComparer.Ordinal) { "DocumentController", "Admin" };
        var adminOnly = new HashSet<string>(StringComparer.Ordinal) { "Admin" };

        var routes = new (string Method, string Path, ISet<string>? AllowedRoles)[]
        {
            ("GET", "/api/me", null),
            ("GET", "/api/knowledge/documents", null),
            ("GET", $"/api/knowledge/documents/{id}", null),
            ("GET", $"/api/knowledge/documents/{id}/chunks", adminOnly),
            ("GET", $"/api/knowledge/documents/{id}/preview", null),
            ("GET", $"/api/knowledge/documents/{id}/download", null),
            ("POST", "/api/knowledge/documents/reprocess", adminOnly),
            ("PUT", $"/api/knowledge/documents/{id}/acl", adminOnly),
            ("GET", "/api/review/items", docCtrlOrAdmin),
            ("POST", $"/api/review/items/{id}/decision", docCtrlOrAdmin),
            ("POST", "/api/ingestion/uploads", docCtrlOrAdmin),
            ("POST", "/api/ingestion/jobs", adminOnly),
            ("GET", "/api/ingestion/jobs", adminOnly),
            ("GET", $"/api/ingestion/jobs/{id}", adminOnly),
            ("POST", "/api/chat/stream", null),
            ("GET", "/api/chat/conversations", null),
            ("GET", $"/api/chat/conversations/{id}", null),
            ("PATCH", $"/api/chat/conversations/{id}", null),
            ("DELETE", $"/api/chat/conversations/{id}", null)
        };

        foreach (var (method, path, allowed) in routes)
        {
            foreach (var role in allRoles)
            {
                var expectAllowed = allowed is null || allowed.Contains(role);
                yield return [method, path, role, expectAllowed];
            }
        }
    }

    [Theory]
    [MemberData(nameof(FiveRoleRouteMatrix))]
    public async Task AllProtectedRoutes_EnforceExactRbacPolicyAcrossAllFiveRoles(
        string method,
        string path,
        string role,
        bool expectPolicyAllowed)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureMatrixFactory(baseFactory);
        using var client = CreateClientWithToken(factory, $"user-{role}", [role], ["operations"]);

        using var req = BuildRequest(method, path);
        using var resp = await client.SendAsync(req);

        Assert.NotEqual(HttpStatusCode.Unauthorized, resp.StatusCode);
        if (expectPolicyAllowed)
            Assert.NotEqual(HttpStatusCode.Forbidden, resp.StatusCode);
        else
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Conversations_EnforceStrictOidcSubOwnership()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureMatrixFactory(baseFactory);

        var convId = Guid.NewGuid();
        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var convRepo = scope.ServiceProvider.GetRequiredService<IConversationRepository>();
            await uow.BeginAsync();
            convRepo.Add(Conversation.Create(convId, "user:owner-sub", "Owner Chat"));
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        using var ownerClient = CreateClientWithToken(factory, "owner-sub", ["Reader"], ["engineering"]);
        using var otherClient = CreateClientWithToken(factory, "other-sub", ["Admin"], ["engineering"]);

        Assert.Equal(HttpStatusCode.OK, (await ownerClient.GetAsync($"/api/chat/conversations/{convId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherClient.GetAsync($"/api/chat/conversations/{convId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherClient.PatchAsJsonAsync($"/api/chat/conversations/{convId}", new { title = "Hijacked" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherClient.DeleteAsync($"/api/chat/conversations/{convId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherClient.PostAsJsonAsync("/api/chat/stream", new { conversationId = convId.ToString(), message = "Hi" })).StatusCode);
    }

    [Fact]
    public void AuthStartup_WithEmptyAuthorityAndValidIssuers_FailsFast()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Auth:Authority", string.Empty);
            b.UseSetting("Hemou:Auth:ValidIssuers:0", string.Empty);
        });

        var ex = Assert.Throws<Microsoft.Extensions.Options.OptionsValidationException>(() => factory.CreateClient());
        Assert.Contains("Authority", ex.Message, StringComparison.Ordinal);
    }

    private WebApplicationFactory<Program> ConfigureMatrixFactory(HemouApiFactory baseFactory)
    {
        var blobDir = Path.Combine(_tempRoot, "blobs");
        Directory.CreateDirectory(blobDir);
        var unitVec = Enumerable.Repeat(0.1f, 1024).ToArray();
        baseFactory.EmbeddingGenerator.GenerateHandler = (vals, _, _) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
                vals.Select(_ => new Embedding<float>(unitVec)).ToList()));

        return baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            b.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            b.UseSetting("Hemou:BlobStore:Provider", "LocalFileSystem");
            b.UseSetting("Hemou:BlobStore:LocalRootPath", blobDir);
            b.UseSetting("Hemou:Ingestion:EnableWorker", "false");
        });
    }

    private static HttpClient CreateClientWithToken(
        WebApplicationFactory<Program> factory,
        string subject,
        string[] roles,
        string[]? groups = null)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestJwtTokenIssuer.IssueToken(subject, roles, groups));
        return client;
    }

    private static HttpRequestMessage BuildRequest(string method, string path)
    {
        var req = new HttpRequestMessage(new HttpMethod(method), path);
        if (path.EndsWith("/uploads", StringComparison.Ordinal))
        {
            var form = new MultipartFormDataContent();
            var bytes = new ByteArrayContent(Encoding.UTF8.GetBytes("# Hello"));
            bytes.Headers.ContentType = new MediaTypeHeaderValue("text/markdown");
            form.Add(bytes, "file", "note.md");
            req.Content = form;
        }
        else if (method is "POST" or "PUT" or "PATCH")
        {
            req.Content = JsonContent.Create(new { });
        }

        return req;
    }

    private static async Task<Guid> SeedRestrictedDocumentAsync(
        WebApplicationFactory<Program> factory,
        string[] allowedPrincipals)
    {
        var docId = Guid.NewGuid();
        var fileBytes = Encoding.UTF8.GetBytes("# Restricted Spec\nConfidential data.");
        using var scope = factory.Services.CreateScope();
        var blobStore = scope.ServiceProvider.GetRequiredService<IBlobStore>();
        var blobRepo = scope.ServiceProvider.GetRequiredService<IStoredBlobRepository>();
        var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
        var db = scope.ServiceProvider.GetRequiredService<HemouWriteDbContext>();

        await using var ms = new MemoryStream(fileBytes);
        var blobDesc = await blobStore.PutAsync(ms);
        if (await blobRepo.GetAsync(blobDesc.Hash) is null)
            blobRepo.Add(StoredBlob.Create(blobDesc.Hash, blobDesc.Size, MimeType.Parse("text/markdown")));

        var doc = Document.StoreAtL0(
            docId,
            "matrix-test",
            docId.ToString("N"),
            "Restricted Spec",
            "restricted.md",
            ".md",
            "text/markdown",
            MimeType.Parse("text/markdown"),
            blobDesc.Size,
            blobDesc.Hash,
            ContentHash.Parse(blobDesc.Hash.Value),
            AccessControlList.Create(allowedPrincipals.Select(Principal.Parse).ToArray()));
        docRepo.Add(doc);
        await db.SaveChangesAsync();
        return docId;
    }
}

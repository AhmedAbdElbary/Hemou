using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge;
using Mediator;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Api.Tests;

[Collection(ApiPostgresCollection.Name)]
public sealed class DescendantAclPropagationTests(ApiPostgresFixture postgres) : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-desc-acl-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public async Task ParentAclRevocation_PropagatesToZipNestedZipAndEmlChildren_DenyingDownloadSearchAndListing()
    {
        Directory.CreateDirectory(_tempRoot);
        var innerZip = BuildZip(("deep/nested-spec.txt", Encoding.UTF8.GetBytes("Nested ZIP confidential pump P-888.")));
        var outerZip = BuildZip(
            ("readme.txt", Encoding.UTF8.GetBytes("Outer ZIP pump P-777.")),
            ("inner.zip", innerZip));

        var emlBytes = BuildEml("Eml Subject", "Body text", "eml-att.txt", "EML attachment pump P-666.");

        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            builder.UseSetting("Hemou:BlobStore:Provider", "LocalFileSystem");
            builder.UseSetting("Hemou:BlobStore:LocalRootPath", Path.Combine(_tempRoot, "blobs"));
            builder.ConfigureServices(services =>
            {
                var fakeEmbedder = new FakeEmbeddingGenerator
                {
                    GenerateHandler = (values, _, _) =>
                    {
                        var results = new GeneratedEmbeddings<Embedding<float>>();
                        foreach (var _ in values)
                        {
                            var vec = new float[1024];
                            vec[0] = 1.0f;
                            results.Add(new Embedding<float>(vec));
                        }
                        return Task.FromResult(results);
                    }
                };
                services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(fakeEmbedder);
            });
        });

        var srcDesc = new IngestionSourceDescriptor("acl-src", KnowledgeSourceKind.Document, _tempRoot, "docs", ["group:engineering"]);
        Guid zipParentId;
        Guid zipChildId;
        Guid zipNestedChildId;
        Guid emlParentId;
        Guid emlChildId;

        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();

            await uow.BeginAsync();
            await svc.IngestFileAsync(new IngestFileItem("bundle.zip", "bundle.zip", () => new MemoryStream(outerZip)), srcDesc);
            await svc.IngestFileAsync(new IngestFileItem("mail.eml", "mail.eml", () => new MemoryStream(emlBytes)), srcDesc);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();

            var allDocs = await docRepo.ListBySourceAsync("acl-src");
            var byExt = allDocs.ToDictionary(d => d.ExternalId, d => d.Id, StringComparer.Ordinal);
            var zipDoc = allDocs.Single(d => d.ExternalId == "bundle.zip");
            zipParentId = zipDoc.Id;
            Assert.True(byExt.TryGetValue("bundle.zip!/readme.txt", out zipChildId), $"zipStatus={zipDoc.Status} err={zipDoc.ErrorMessage} parser={zipDoc.ParserName} Keys: {string.Join(", ", byExt.Keys)}");
            Assert.True(byExt.TryGetValue("bundle.zip!/inner.zip!/deep/nested-spec.txt", out zipNestedChildId), $"Keys: {string.Join(", ", byExt.Keys)}");
            Assert.True(byExt.TryGetValue("mail.eml", out emlParentId), $"Keys: {string.Join(", ", byExt.Keys)}");
            Assert.True(byExt.TryGetValue("mail.eml!/eml-att.txt", out emlChildId), $"Keys: {string.Join(", ", byExt.Keys)}");
        }

        using var engClient = factory.CreateClient();
        engClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestJwtTokenIssuer.IssueToken("eng-user", ["Engineer"], ["engineering"]));

        // Before revocation: engineer can download all children
        Assert.Equal(HttpStatusCode.OK, (await engClient.GetAsync($"/api/knowledge/documents/{zipChildId}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await engClient.GetAsync($"/api/knowledge/documents/{zipNestedChildId}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await engClient.GetAsync($"/api/knowledge/documents/{emlChildId}/download")).StatusCode);

        // Admin revokes group:engineering on both parents (sets ACL to group:admin)
        using var adminClient = factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestJwtTokenIssuer.IssueToken("admin-user", ["Admin"], ["admin"]));

        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PutAsJsonAsync($"/api/knowledge/documents/{zipParentId}/acl", new { allowedPrincipals = new[] { "group:admin" } })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PutAsJsonAsync($"/api/knowledge/documents/{emlParentId}/acl", new { allowedPrincipals = new[] { "group:admin" } })).StatusCode);

        // After revocation: engineer gets 404 on child downloads, and children are absent from listing & search
        Assert.Equal(HttpStatusCode.NotFound, (await engClient.GetAsync($"/api/knowledge/documents/{zipChildId}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await engClient.GetAsync($"/api/knowledge/documents/{zipNestedChildId}/download")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await engClient.GetAsync($"/api/knowledge/documents/{emlChildId}/download")).StatusCode);

        var listBody = await (await engClient.GetAsync("/api/knowledge/documents?source=acl-src")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(zipChildId.ToString(), listBody);
        Assert.DoesNotContain(zipNestedChildId.ToString(), listBody);
        Assert.DoesNotContain(emlChildId.ToString(), listBody);

        using (var scope = factory.Services.CreateScope())
        {
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            var searchZip = await mediator.Send(new HybridSearchQuery("Nested ZIP confidential pump P-888", ["group:engineering"], TopK: 5));
            Assert.DoesNotContain(searchZip.Hits, h => h.DocumentId == zipNestedChildId || h.DocumentId == zipChildId);

            var searchEml = await mediator.Send(new HybridSearchQuery("EML attachment pump P-666", ["group:engineering"], TopK: 5));
            Assert.DoesNotContain(searchEml.Hits, h => h.DocumentId == emlChildId);
        }

        // Reprocess child after parent revocation -> must NOT widen ACL back to source.AllowedPrincipals
        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
            await uow.BeginAsync();
            var childDoc = await docRepo.GetAsync(zipChildId);
            Assert.NotNull(childDoc);
            await svc.ReprocessFromBlobAsync(childDoc, srcDesc);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        Assert.Equal(HttpStatusCode.NotFound, (await engClient.GetAsync($"/api/knowledge/documents/{zipChildId}/download")).StatusCode);
        using (var scope = factory.Services.CreateScope())
        {
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            var searchAfterReprocess = await mediator.Send(new HybridSearchQuery("Outer ZIP pump P-777", ["group:engineering"], TopK: 5));
            Assert.DoesNotContain(searchAfterReprocess.Hits, h => h.DocumentId == zipChildId);
        }
    }

    [Fact]
    public async Task ListDocuments_CorrelatedAncestorCte_ReturnsAccessibleDocEvenWhenInaccessibleArchiveExists()
    {
        Directory.CreateDirectory(_tempRoot);
        var secretZip = BuildZip(("secret.txt", Encoding.UTF8.GetBytes("Top secret")));

        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            builder.UseSetting("Hemou:BlobStore:Provider", "LocalFileSystem");
            builder.UseSetting("Hemou:BlobStore:LocalRootPath", Path.Combine(_tempRoot, "blobs-cte"));
            builder.ConfigureServices(services =>
            {
                var fakeEmbedder = new FakeEmbeddingGenerator
                {
                    GenerateHandler = (values, _, _) =>
                    {
                        var results = new GeneratedEmbeddings<Embedding<float>>();
                        foreach (var _ in values)
                        {
                            var vec = new float[1024];
                            vec[0] = 1.0f;
                            results.Add(new Embedding<float>(vec));
                        }
                        return Task.FromResult(results);
                    }
                };
                services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(fakeEmbedder);
            });
        });

        var adminSrc = new IngestionSourceDescriptor("admin-only-src", KnowledgeSourceKind.Document, _tempRoot, "docs", ["group:admin"]);
        var engSrc = new IngestionSourceDescriptor("eng-open-src", KnowledgeSourceKind.Document, _tempRoot, "docs", ["group:engineering"]);

        Guid accessibleDocId;
        Guid inaccessibleChildId;
        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();

            await uow.BeginAsync();
            await svc.IngestFileAsync(new IngestFileItem("secret.zip", "secret.zip", () => new MemoryStream(secretZip)), adminSrc);
            await svc.IngestFileAsync(new IngestFileItem("open-guide.txt", "open-guide.txt", () => new MemoryStream(Encoding.UTF8.GetBytes("Open engineering guide"))), engSrc);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();

            inaccessibleChildId = (await docRepo.GetBySourceAndExternalIdAsync("admin-only-src", "secret.zip!/secret.txt"))!.Id;
            accessibleDocId = (await docRepo.GetBySourceAndExternalIdAsync("eng-open-src", "open-guide.txt"))!.Id;
        }

        using var engClient = factory.CreateClient();
        engClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestJwtTokenIssuer.IssueToken("eng-cte", ["Engineer"], ["engineering"]));

        var listResp = await engClient.GetAsync("/api/knowledge/documents?source=eng-open-src");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        var listBody = await listResp.Content.ReadAsStringAsync();
        Assert.Contains(accessibleDocId.ToString(), listBody);
        Assert.DoesNotContain(inaccessibleChildId.ToString(), listBody);
    }

    [Fact]
    public async Task ChildReprocess_RevokeParentAclDuringParse_DoesNotRestoreRevokedPrincipal()
    {
        Directory.CreateDirectory(_tempRoot);
        var zipBytes = BuildZip(("child.txt", Encoding.UTF8.GetBytes("Turbine maintenance guide")));
        var pauseNextEmbedding = false;
        var enteredEmbedding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseEmbedding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            builder.UseSetting("Hemou:BlobStore:Provider", "LocalFileSystem");
            builder.UseSetting("Hemou:BlobStore:LocalRootPath", Path.Combine(_tempRoot, "blobs-race"));
            builder.UseSetting("Hemou:Caching:EmbeddingCacheMaxEntries", "0");
            builder.ConfigureServices(services =>
            {
                var fakeEmbedder = new FakeEmbeddingGenerator
                {
                    GenerateHandler = (inputs, _, _) =>
                    {
                        if (Volatile.Read(ref pauseNextEmbedding))
                        {
                            enteredEmbedding.TrySetResult();
                            releaseEmbedding.Task.GetAwaiter().GetResult();
                        }

                        var results = new GeneratedEmbeddings<Embedding<float>>();
                        foreach (var _ in inputs)
                        {
                            var vec = new float[1024];
                            vec[0] = 1.0f;
                            results.Add(new Embedding<float>(vec));
                        }
                        return Task.FromResult(results);
                    }
                };
                services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(fakeEmbedder);
            });
        });

        var src = new IngestionSourceDescriptor(
            "revoke-during-parse-src",
            KnowledgeSourceKind.Document,
            _tempRoot,
            "docs",
            ["group:engineering", "group:ops"]);

        Guid parentId;
        Guid childId;
        using (var scope = factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();

            await uow.BeginAsync();
            await svc.IngestFileAsync(
                new IngestFileItem("bundle.zip", "bundle.zip", () => new MemoryStream(zipBytes)),
                src);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();

            parentId = (await docRepo.GetBySourceAndExternalIdAsync("revoke-during-parse-src", "bundle.zip"))!.Id;
            childId = (await docRepo.GetBySourceAndExternalIdAsync("revoke-during-parse-src", "bundle.zip!/child.txt"))!.Id;
        }

        // Pause child reprocess mid-flight (inside embedding generation, after parsing & before ReloadFreshAsync/commit),
        // then revoke group:engineering on parent in a concurrent admin request before reprocess commits.
        Volatile.Write(ref pauseNextEmbedding, true);
        var reprocessTask = Task.Run(async () =>
        {
            using var reprocessScope = factory.Services.CreateScope();
            var svc = reprocessScope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            var uow = reprocessScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var docRepo = reprocessScope.ServiceProvider.GetRequiredService<IDocumentRepository>();
            var childDoc = await docRepo.GetAsync(childId);
            Assert.NotNull(childDoc);

            await uow.BeginAsync();
            await svc.ReprocessFromBlobAsync(childDoc!, src);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        });

        await enteredEmbedding.Task.WaitAsync(TimeSpan.FromSeconds(15));

        using var adminClient = factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestJwtTokenIssuer.IssueToken("admin-race", ["Admin"], ["ops"]));
        var aclResp = await adminClient.PutAsJsonAsync(
            $"/api/knowledge/documents/{parentId}/acl",
            new { allowedPrincipals = new[] { "group:ops" } });
        Assert.Equal(HttpStatusCode.NoContent, aclResp.StatusCode);

        Volatile.Write(ref pauseNextEmbedding, false);
        releaseEmbedding.SetResult();
        await reprocessTask;

        using var engClient = factory.CreateClient();
        engClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestJwtTokenIssuer.IssueToken("eng-race", ["Engineer"], ["engineering"]));

        var dlResp = await engClient.GetAsync($"/api/knowledge/documents/{childId}/download");
        Assert.Equal(HttpStatusCode.NotFound, dlResp.StatusCode);

        using (var verifyScope = factory.Services.CreateScope())
        {
            var mediator = verifyScope.ServiceProvider.GetRequiredService<IMediator>();
            var engSearch = await mediator.Send(new HybridSearchQuery("Turbine maintenance", ["group:engineering"], TopK: 10));
            Assert.DoesNotContain(engSearch.Hits, h => h.DocumentId == childId);

            var opsSearch = await mediator.Send(new HybridSearchQuery("Turbine maintenance", ["group:ops"], TopK: 10));
            Assert.Contains(opsSearch.Hits, h => h.DocumentId == childId);
        }
    }

    private static byte[] BuildZip(params (string Name, byte[] Content)[] entries)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                using var es = entry.Open();
                es.Write(content, 0, content.Length);
            }
        }
        return ms.ToArray();
    }

    private static byte[] BuildEml(string subject, string body, string attName, string attText)
    {
        var raw =
            $"From: sender@example.com\r\n" +
            $"To: recipient@example.com\r\n" +
            $"Subject: {subject}\r\n" +
            $"MIME-Version: 1.0\r\n" +
            $"Content-Type: multipart/mixed; boundary=\"bnd-hemou-1\"\r\n\r\n" +
            $"--bnd-hemou-1\r\n" +
            $"Content-Type: text/plain; charset=utf-8\r\n\r\n" +
            $"{body}\r\n" +
            $"--bnd-hemou-1\r\n" +
            $"Content-Type: text/plain; name=\"{attName}\"\r\n" +
            $"Content-Disposition: attachment; filename=\"{attName}\"\r\n\r\n" +
            $"{attText}\r\n" +
            $"--bnd-hemou-1--\r\n";
        return Encoding.UTF8.GetBytes(raw);
    }
}

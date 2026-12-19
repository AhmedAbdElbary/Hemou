using System.Diagnostics;
using Dapper;
using Hemou.Application;
using Hemou.Application.Common;
using Hemou.Application.Conversation;
using Hemou.Application.Retrieval;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Domain.Conversation;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Conversation;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Hemou.Infrastructure.SoftwareKnowledge;
using Mediator;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

// US-7: "what breaks if OrderPlaced changes" over the three synced sample repositories.
[Collection(PostgresCollection.Name)]
public sealed class ServiceGraphImpactIntegrationTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private static readonly string[] Repositories = ["order-service", "billing-service", "notification-worker"];
    private static readonly string[] DevPrincipals = ["role:dev"];

    private string _dbName = null!;
    private string _tempRoot = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m10_graphimpact_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{_dbName}\";");
        }

        var connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = _dbName }.ConnectionString;
        _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou_m10_impact_{Guid.NewGuid():N}");

        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Hemou"] = connectionString,
            ["Hemou:Ai:Provider"] = "Ollama",
            ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
            ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
            ["Hemou:Ai:EmbeddingModel"] = "qwen3-embedding:0.6b",
            ["Hemou:Ai:EmbeddingDimensions"] = "1024",
            ["Hemou:Ai:Temperature"] = "0.2",
            ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingModel"] = "qwen3-embedding:0.6b",
            ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingDimensions"] = "1024",
            ["Hemou:Knowledge:IndexProfiles:docs:FullTextConfig"] = "english",
            ["Hemou:Knowledge:IndexProfiles:docs:Chunking:TargetTokens"] = "400",
            ["Hemou:Knowledge:IndexProfiles:docs:Chunking:MaxTokens"] = "512",
            ["Hemou:Knowledge:IndexProfiles:docs:Chunking:OverlapTokens"] = "50",
            ["Hemou:Ingestion:EmbeddingBatchSize"] = "16",
            ["Hemou:CodeKnowledge:WorkspaceRoot"] = Path.Combine(_tempRoot, "ws"),
            ["Hemou:CodeKnowledge:SnapshotRoot"] = Path.Combine(_tempRoot, "snaps")
        };

        for (var i = 0; i < Repositories.Length; i++)
        {
            var name = Repositories[i];
            var work = Path.Combine(_tempRoot, "work", name);
            var bare = Path.Combine(_tempRoot, "remotes", name + ".git");
            CopyDirectory(Path.Combine(SamplesRoot(), name), work);
            RunGit(work, "init", "-b", "main");
            RunGit(work, "config", "user.email", "test@hemou.local");
            RunGit(work, "config", "user.name", "Hemou Test");
            RunGit(work, "config", "core.autocrlf", "false");
            RunGit(work, "add", "-A");
            RunGit(work, "commit", "-m", "initial");
            Directory.CreateDirectory(Path.GetDirectoryName(bare)!);
            RunGit(_tempRoot, "clone", "--bare", work, bare);

            settings[$"Hemou:CodeKnowledge:Repositories:{i}:Name"] = name;
            settings[$"Hemou:CodeKnowledge:Repositories:{i}:RemoteUrl"] = new Uri(bare).AbsoluteUri;
            settings[$"Hemou:CodeKnowledge:Repositories:{i}:Branch"] = "main";
            settings[$"Hemou:CodeKnowledge:Repositories:{i}:AllowedPrincipals:0"] = "role:dev";
        }

        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddLogging();
        services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);
        services.AddHemouApplication();
        services.AddHemouAi(config);
        services.AddHemouPersistence(config);
        services.AddHemouAuditAndOutbox(config);
        services.AddHemouRetrieval(config);
        services.AddHemouSoftwareKnowledge(config);
        services.AddHemouConversation();
        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<DbMigrationRunner>().RunMigrations();

        foreach (var name in Repositories)
        {
            using var scope = _provider.CreateScope();
            var result = await scope.ServiceProvider.GetRequiredService<IMediator>().Send(new SyncRepositoryCommand(name));
            Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.ToString());
        }
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        await using var adminConn = new NpgsqlConnection(postgres.ConnectionString);
        await adminConn.OpenAsync();
        await adminConn.ExecuteAsync(
            "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @dbName AND pid <> pg_backend_pid();",
            new { dbName = _dbName });
        await adminConn.ExecuteAsync($"DROP DATABASE IF EXISTS \"{_dbName}\";");

        try
        {
            if (Directory.Exists(_tempRoot))
            {
                foreach (var file in Directory.EnumerateFiles(_tempRoot, "*", SearchOption.AllDirectories))
                    File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
        }
    }

    [Fact]
    public async Task OrderPlaced_Upstream_ReturnsPublisherAndBothConsumers_WithSameCommitEvidence()
    {
        using var scope = _provider.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<IServiceGraphReadService>();

        var seed = (await graph.SearchNodesAsync("OrderPlaced", DevPrincipals, 10))[0];
        Assert.Equal("EventMessage", seed.Kind);
        Assert.Equal("OrderPlaced", seed.DisplayName);

        var impact = await graph.GetImpactAsync(new GraphImpactQuery(seed.Id, GraphTraversalDirection.Upstream, 2), DevPrincipals);

        Assert.NotNull(impact);
        Assert.Equal(
            ["service:local/billing-service", "service:local/notification-worker", "service:local/order-service"],
            impact.Nodes.Where(n => n.Kind == "Service").Select(n => n.CanonicalKey).Order(StringComparer.Ordinal).ToArray());
        Assert.False(impact.Truncated);

        var publishes = impact.Edges.First(e => e.Kind == "Publishes");
        var evidence = await graph.GetEdgeEvidenceAsync(publishes.Id, DevPrincipals);
        Assert.NotNull(evidence);
        Assert.False(evidence.Stale);
        Assert.Contains("order.placed", evidence.Snippet);
        Assert.Equal(publishes.Evidence, evidence.Edge.Evidence);
    }

    [Fact]
    public async Task OrderCreated_Upstream_DoesNotReturnBillingOrNotification()
    {
        using var scope = _provider.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<IServiceGraphReadService>();

        var channel = (await graph.SearchNodesAsync("order.created", DevPrincipals, 10))[0];
        var impact = await graph.GetImpactAsync(new GraphImpactQuery(channel.Id, GraphTraversalDirection.Upstream, 4), DevPrincipals);

        var services = impact!.Nodes.Where(n => n.Kind == "Service").Select(n => n.CanonicalKey).ToArray();
        Assert.Equal(["service:local/order-service"], services);
    }

    [Fact]
    public async Task GraphRagExpander_ResolvesOrderPlaced_AndReturnsCodeLocatorEvidence()
    {
        using var scope = _provider.CreateScope();
        var expander = scope.ServiceProvider.GetRequiredService<IGraphRagExpander>();
        Assert.True(expander.Enabled);

        var expansion = await expander.ExpandAsync("What breaks if I change the OrderPlaced event?", DevPrincipals);

        Assert.NotNull(expansion);
        Assert.Equal("OrderPlaced", expansion.SeedDisplayName);
        Assert.Equal(3, expansion.AffectedServices.Count);
        Assert.NotEmpty(expansion.EvidenceHits);
        Assert.All(expansion.EvidenceHits, h =>
        {
            Assert.NotNull(h.CodeLocator);
            Assert.Equal("code", h.IndexProfile);
            Assert.Matches("^[0-9a-f]{40}$", h.CodeLocator.CommitSha);
        });

        var orderCreated = await expander.ExpandAsync("Who consumes order.created?", DevPrincipals);
        Assert.NotNull(orderCreated);
        Assert.DoesNotContain(orderCreated.AffectedServices, s => s.Contains("billing", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(orderCreated.AffectedServices, s => s.Contains("notification", StringComparison.OrdinalIgnoreCase));

        Assert.Null(await expander.ExpandAsync("What breaks if I change the OrderPlaced event?", ["role:outsider"]));
    }

    [Fact]
    public async Task FilterAuthorizedEdgeIds_MatchesEvidenceAccess_AndDropsHiddenOrRevokedEdges()
    {
        using var scope = _provider.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<IServiceGraphReadService>();
        var seed = (await graph.SearchNodesAsync("OrderPlaced", DevPrincipals, 10))[0];
        var impact = await graph.GetImpactAsync(new GraphImpactQuery(seed.Id, GraphTraversalDirection.Upstream, 2), DevPrincipals);
        var edgeIds = impact!.Edges.Select(e => e.Id).ToArray();
        Assert.NotEmpty(edgeIds);

        var unknown = Guid.NewGuid();
        Assert.Equal(edgeIds.ToHashSet(), await graph.FilterAuthorizedEdgeIdsAsync([.. edgeIds, unknown], DevPrincipals));
        Assert.Empty(await graph.FilterAuthorizedEdgeIdsAsync(edgeIds, ["role:outsider"]));
        Assert.Empty(await graph.FilterAuthorizedEdgeIdsAsync(edgeIds, []));

        await RevokeRepositoryAsync("notification-worker");

        var visible = await graph.FilterAuthorizedEdgeIdsAsync(edgeIds, DevPrincipals);
        Assert.NotEmpty(visible);
        Assert.True(visible.Count < edgeIds.Length);
        foreach (var edgeId in edgeIds)
            Assert.Equal(await graph.GetEdgeEvidenceAsync(edgeId, DevPrincipals) is not null, visible.Contains(edgeId));
    }

    [Fact]
    public async Task GraphCitedAnswer_SurvivesHistoryReloadWithSeed_AndIsRedactedAfterRepositoryRevocation()
    {
        const string owner = "user:graph-reader";
        string[] principals = [owner, "role:dev"];
        Guid conversationId;
        Guid seedId;
        Guid edgeId;
        using (var scope = _provider.CreateScope())
        {
            var graph = scope.ServiceProvider.GetRequiredService<IServiceGraphReadService>();
            var seed = (await graph.SearchNodesAsync("OrderPlaced", DevPrincipals, 10))[0];
            var impact = await graph.GetImpactAsync(new GraphImpactQuery(seed.Id, GraphTraversalDirection.Upstream, 2), DevPrincipals);
            var edge = impact!.Edges.First(e => e.Kind == "Publishes" && e.Evidence.Repository == "order-service");
            seedId = seed.Id;
            edgeId = edge.Id;

            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var repo = scope.ServiceProvider.GetRequiredService<IConversationRepository>();
            await uow.BeginAsync();
            var conversation = Domain.Conversation.Conversation.Create(Guid.NewGuid(), owner, "Graph impact");
            conversation.AppendUserMessage(owner, Guid.NewGuid(), "What breaks if OrderPlaced changes?");
            var citation = new Citation(
                edge.Id,
                edge.Id,
                $"order-service/{edge.Evidence.Path}",
                null,
                edge.Evidence.CommitSha,
                null,
                null,
                null,
                null,
                null,
                null,
                "order-service Publishes OrderPlaced",
                new CodeCitation("order-service", edge.Evidence.Path, edge.Evidence.CommitSha, edge.Evidence.StartLine, edge.Evidence.EndLine, null, "cite"),
                "code",
                GraphSeedNodeId: seed.Id);
            var answer = conversation.AppendAssistantMessage(owner, Guid.NewGuid(), "billing-service is potentially affected [1].", [citation], new HashSet<Guid> { edge.Id });
            repo.Add(conversation);
            await uow.SaveChangesAsync();
            await repo.SaveCitationsAsync(answer.Id, [citation]);
            await uow.CommitAsync();
            conversationId = conversation.Id;
        }

        var reloaded = await GetConversationAsync(conversationId, principals);
        var assistant = reloaded.Messages.Single(m => m.Role == "assistant");
        Assert.Equal("billing-service is potentially affected [1].", assistant.Content);
        var reloadedCitation = Assert.Single(assistant.Citations);
        Assert.Equal(edgeId, reloadedCitation.ChunkId);
        Assert.Equal(seedId, reloadedCitation.GraphSeedNodeId);

        await RevokeRepositoryAsync("order-service");

        var redacted = await GetConversationAsync(conversationId, principals);
        var redactedAssistant = redacted.Messages.Single(m => m.Role == "assistant");
        Assert.Equal("[Content redacted: source access revoked]", redactedAssistant.Content);
        Assert.Empty(redactedAssistant.Citations);
    }

    private async Task<ConversationDetailDto> GetConversationAsync(Guid conversationId, string[] principals)
    {
        using var scope = _provider.CreateScope();
        var detail = await scope.ServiceProvider.GetRequiredService<IMediator>().Send(new GetConversationQuery(conversationId, principals));
        Assert.NotNull(detail);
        return detail;
    }

    private async Task RevokeRepositoryAsync(string repository)
    {
        await using var conn = await _provider.GetRequiredService<NpgsqlDataSource>().OpenConnectionAsync();
        await conn.ExecuteAsync(
            "UPDATE software_knowledge.code_repositories SET allowed_principals = ARRAY['role:other'] WHERE name = @repository;",
            new { repository });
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

    private static void RunGit(string workingDir, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi)!;
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
    }
}

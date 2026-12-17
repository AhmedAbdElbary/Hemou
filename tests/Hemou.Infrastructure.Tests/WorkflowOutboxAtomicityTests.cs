using Dapper;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Application.Workflow;
using Hemou.Domain.Workflow;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Hemou.Infrastructure.Workflow.Persistence;
using Hemou.SharedKernel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class WorkflowOutboxAtomicityTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private string _dbName = null!;
    private string _connectionString = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m6_wfoutbox_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{_dbName}\";");
        }

        _connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = _dbName
        }.ConnectionString;

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = _connectionString,
                ["Hemou:Persistence:RunMigrationsOnStartup"] = "true",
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
                ["Hemou:Ingestion:EmbeddingBatchSize"] = "16"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHemouAi(config);
        services.AddHemouPersistence(config);
        services.AddHemouRetrieval(config);
        services.AddHemouAuditAndOutbox(config);
        services.AddScoped<IWorkflowRunRepository, EfWorkflowRunRepository>();
        services.AddScoped<IApprovalRequestRepository, EfApprovalRequestRepository>();
        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<DbMigrationRunner>().RunMigrations();
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        await using var adminConn = new NpgsqlConnection(postgres.ConnectionString);
        await adminConn.OpenAsync();
        await adminConn.ExecuteAsync(
            $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @dbName AND pid <> pg_backend_pid();",
            new { dbName = _dbName });
        await adminConn.ExecuteAsync($"DROP DATABASE IF EXISTS \"{_dbName}\";");
    }

    [Fact]
    public async Task WorkflowOutbox_RollbackLeavesZeroOutboxRows_CommitPersistsStateAndPairedEventsAtomically()
    {
        var requester = Principal.Parse("user:requester-1");
        var approver = Principal.Parse("user:approver-1");
        var now = DateTimeOffset.UtcNow;

        var run = WorkflowRun.Start(Guid.NewGuid(), requester, [], now);
        var diff = new ActionDiff("{}", "{\"status\":\"Open\"}", "{\"tag\":\"P-101\"}", null);
        var approval = ApprovalRequest.Create(
            run.Id,
            "create_change_request",
            "P-101",
            diff,
            [],
            requester,
            new IdempotencyKey("idem-key-1"),
            new string('a', 64),
            now.AddMinutes(30),
            now);

        using (var seedScope = _provider.CreateScope())
        {
            var uow = seedScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var runRepo = seedScope.ServiceProvider.GetRequiredService<IWorkflowRunRepository>();
            var appRepo = seedScope.ServiceProvider.GetRequiredService<IApprovalRequestRepository>();
            await uow.BeginAsync();
            await runRepo.AddAsync(run);
            await uow.SaveChangesAsync();
            await appRepo.AddAsync(approval);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        // 1. Rollback leaves 0 outbox rows and keeps approval Pending
        using (var rbScope = _provider.CreateScope())
        {
            var uow = rbScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var appRepo = rbScope.ServiceProvider.GetRequiredService<IApprovalRequestRepository>();
            var outbox = rbScope.ServiceProvider.GetRequiredService<IIntegrationEventOutbox>();

            await uow.BeginAsync();
            var loaded = await appRepo.GetByIdAsync(approval.Id);
            Assert.NotNull(loaded);
            loaded.Reject(approver, enforceSeparationOfDuties: true, "rollback test", now.AddSeconds(5));
            await appRepo.UpdateAsync(loaded);
            WorkflowEventPublisher.EnqueueAudit(outbox, loaded, "Rejected", now.AddSeconds(5));
            await uow.RollbackAsync();
        }

        await using (var conn = new NpgsqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            var outboxCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM hemou_meta.outbox_messages;");
            Assert.Equal(0, outboxCount);

            var status = await conn.ExecuteScalarAsync<string>(
                "SELECT status FROM workflow.approval_requests WHERE id = @Id;",
                new { Id = approval.Id.Value });
            Assert.Equal("Pending", status);
        }

        // 2. Commit persists Executed state + both ApprovalDecisionAuditedV1 and WriteToolExecutedV1 together
        using (var commitScope = _provider.CreateScope())
        {
            var uow = commitScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var appRepo = commitScope.ServiceProvider.GetRequiredService<IApprovalRequestRepository>();
            var outbox = commitScope.ServiceProvider.GetRequiredService<IIntegrationEventOutbox>();

            await uow.BeginAsync();
            var loaded = await appRepo.GetByIdAsync(approval.Id);
            Assert.NotNull(loaded);
            loaded.ClaimForExecution(approver, null, enforceSeparationOfDuties: true, "approved", now.AddSeconds(10));
            loaded.MarkDispatchAttempted(now.AddSeconds(11));
            loaded.MarkExecuted(approver, now.AddSeconds(12));
            await appRepo.UpdateAsync(loaded);
            WorkflowEventPublisher.EnqueueAudit(outbox, loaded, "Executed", now.AddSeconds(12), approver.ToString());
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        await using (var conn = new NpgsqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            var types = (await conn.QueryAsync<string>(
                "SELECT event_type FROM hemou_meta.outbox_messages ORDER BY id ASC;")).ToArray();
            Assert.Equal(["ApprovalDecisionAudited", "WriteToolExecuted"], types);

            var status = await conn.ExecuteScalarAsync<string>(
                "SELECT status FROM workflow.approval_requests WHERE id = @Id;",
                new { Id = approval.Id.Value });
            Assert.Equal("Executed", status);
        }
    }

    [Fact]
    public void EditAndApprove_AttributesActorToAuthenticatedEditor_NotRequester()
    {
        var requester = Principal.Parse("user:requester-probe");
        var editor = Principal.Parse("user:approver-editor");
        var now = DateTimeOffset.UtcNow;

        var approval = ApprovalRequest.Create(
            WorkflowRunId.New(),
            "create_change_request",
            "P-101",
            new ActionDiff("{}", "{}", "{}", null),
            [],
            requester,
            new IdempotencyKey("idem-edit"),
            new string('b', 64),
            now.AddMinutes(30),
            now);

        approval.RequireReconfirmation(
            new ActionDiff("{}", "{\"edited\":true}", "{\"edited\":true}", null),
            new string('c', 64),
            "edited args",
            "{\"edited\":true}",
            now.AddSeconds(5));

        Assert.Null(approval.ApproverPrincipal);

        var outbox = new CapturingOutbox();
        WorkflowEventPublisher.EnqueueAudit(outbox, approval, "ReconfirmationRequired", now.AddSeconds(5), editor.ToString());

        var evt = Assert.IsType<ApprovalDecisionAuditedV1>(Assert.Single(outbox.Events));
        Assert.Equal("user:approver-editor", evt.ActorPrincipal);
        Assert.Equal("user:approver-editor", evt.ApproverPrincipal);
        Assert.NotEqual(requester.ToString(), evt.ActorPrincipal);
    }

    private sealed class CapturingOutbox : IIntegrationEventOutbox
    {
        public List<IIntegrationEvent> Events { get; } = [];
        public void Enqueue(IIntegrationEvent integrationEvent) => Events.Add(integrationEvent);
        public IReadOnlyList<IIntegrationEvent> Drain() => Events.ToArray();
        public Task PersistImmediateAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}

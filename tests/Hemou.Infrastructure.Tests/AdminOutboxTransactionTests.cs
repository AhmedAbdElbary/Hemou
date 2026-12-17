using Dapper;
using Hemou.Application.Admin;
using Hemou.Application.Admin.Commands;
using Hemou.Application.Common;
using Hemou.Infrastructure.Admin;
using Hemou.Infrastructure.Deployment;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class AdminOutboxTransactionTests(PostgresContainerFixture postgres)
{
    [Fact]
    public async Task AdminHandler_WithOutboxUnitOfWork_RolledBackHasZeroOutboxRows_CommittedHasOneWithChangedAndPrincipalCount()
    {
        var dbOptions = Options.Create(new DatabaseOptions { Hemou = postgres.ConnectionString });
        var safetyOptions = Options.Create(new DatabaseSafetyOptions());
        var deploymentOptions = Options.Create(new DeploymentOptions());
        new DbMigrationRunner(
            dbOptions,
            NullLogger<DbMigrationRunner>.Instance,
            new DatabasePreflightChecker(dbOptions, safetyOptions, deploymentOptions),
            new PreMigrationBackupGate(safetyOptions, TimeProvider.System)).RunMigrations();

        await using var dataSource = NpgsqlDataSource.Create(postgres.ConnectionString);
        await using (var cleanConn = await dataSource.OpenConnectionAsync())
        {
            await cleanConn.ExecuteAsync("DELETE FROM hemou_meta.outbox_messages WHERE event_type = 'AdminChangeAudited';");
            await cleanConn.ExecuteAsync("DELETE FROM hemou_meta.admin_sources WHERE name IN ('tx-rollback-src', 'tx-commit-src');");
        }

        var dbSession = new TestDbSession();
        var connFactory = new FixedConnectionFactory(postgres.ConnectionString);
        var dbOpts = new DbContextOptionsBuilder<HemouWriteDbContext>()
            .UseNpgsql(postgres.ConnectionString)
            .Options;
        await using var writeDb = new HemouWriteDbContext(dbOpts);
        var efUow = new EfCoreUnitOfWork(writeDb, dbSession);
        var outbox = new ScopedIntegrationEventOutbox(connFactory);
        using var uow = new OutboxUnitOfWorkDecorator(efUow, outbox, dbSession);

        var repo = new AdminConfigurationRepository(dbSession, new ConfigurationBuilder().Build());

        // 1. Rolled-back transaction via UoW + Outbox -> 0 source rows and 0 outbox rows
        await uow.BeginAsync();
        await repo.UpsertSourceAsync("tx-rollback-direct", new AdminSourceDto("tx-rollback-direct", "Document", ".", "docs", ["group:eng"], true, DateTimeOffset.UtcNow));
        outbox.Enqueue(new Hemou.Application.Audit.Contracts.AdminChangeAuditedV1(Guid.NewGuid(), DateTimeOffset.UtcNow, "corr", "admin-1", "AdminSourceUpserted", "source:tx-rollback-direct", true, 1));
        await uow.RollbackAsync();

        await using (var verifyConn = await dataSource.OpenConnectionAsync())
        {
            var srcCount = await verifyConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM hemou_meta.admin_sources WHERE name = 'tx-rollback-direct';");
            var outboxCount = await verifyConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM hemou_meta.outbox_messages WHERE event_type = 'AdminChangeAudited' AND payload_json::text LIKE '%tx-rollback-direct%';");
            Assert.Equal(0, srcCount);
            Assert.Equal(0, outboxCount);
        }

        // 2. Committed handler -> 1 source row and exactly 1 AdminChangeAudited outbox row (Changed=true, PrincipalCount=2)
        var okHandler = new UpsertAdminSourceHandler(repo, new NoOpSnapshotProvider(), uow, outbox);
        var res = await okHandler.Handle(
            new UpsertAdminSourceCommand(
                "tx-commit-src",
                new AdminSourceDto("tx-commit-src", "Document", ".", "docs", ["group:eng", "group:qa"], true, DateTimeOffset.UtcNow),
                "admin-1"),
            CancellationToken.None);
        Assert.True(res.IsSuccess);

        // 3. No-op repeat PUT -> Changed=false in outbox payload
        var repeatRes = await okHandler.Handle(
            new UpsertAdminSourceCommand(
                "tx-commit-src",
                new AdminSourceDto("tx-commit-src", "Document", ".", "docs", ["group:eng", "group:qa"], true, DateTimeOffset.UtcNow),
                "admin-1"),
            CancellationToken.None);
        Assert.True(repeatRes.IsSuccess);

        await using (var verifyConn = await dataSource.OpenConnectionAsync())
        {
            var srcCount = await verifyConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM hemou_meta.admin_sources WHERE name = 'tx-commit-src';");
            var payloads = (await verifyConn.QueryAsync<string>(
                "SELECT payload_json::text FROM hemou_meta.outbox_messages WHERE event_type = 'AdminChangeAudited' AND payload_json::text LIKE '%tx-commit-src%' ORDER BY occurred_at;")).ToArray();
            Assert.Equal(1, srcCount);
            Assert.Equal(2, payloads.Length);
            Assert.Contains("\"Changed\": true", payloads[0]);
            Assert.Contains("\"PrincipalCount\": 2", payloads[0]);
            Assert.Contains("\"Changed\": false", payloads[1]);
        }
    }

    private sealed class FixedConnectionFactory(string connStr) : IDbConnectionFactory
    {
        public async Task<System.Data.Common.DbConnection> OpenConnectionAsync(CancellationToken cancellationToken = default)
        {
            var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync(cancellationToken);
            return conn;
        }
    }

    private sealed class NoOpSnapshotProvider : IAdminConfigurationSnapshotProvider
    {
        public AdminConfigurationSnapshot Current { get; } = new(0, [], [], [], [], null);
        public Task RefreshAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class TestDbSession : IDbSession
    {
        public NpgsqlConnection? Connection { get; private set; }
        public NpgsqlTransaction? Transaction { get; private set; }
        public void Attach(NpgsqlConnection connection, NpgsqlTransaction transaction) { Connection = connection; Transaction = transaction; }
        public void Clear() { Connection = null; Transaction = null; }
    }
}

using System.Diagnostics.Metrics;
using Dapper;
using DbUp;
using DbUp.Engine;
using Hemou.Application.Common.Behaviors;
using Hemou.Infrastructure.Deployment;
using Hemou.Infrastructure.Observability;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class DatabasePreflightAndBackupGateTests(PostgresContainerFixture postgres) : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"hemou-preflight-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task Preflight_PlainPostgresWithoutPgVector_IsRejected()
    {
        await using var plainContainer = new PostgreSqlBuilder("postgres:17-alpine")
            .WithDatabase("hemou_plain")
            .WithUsername("hemou")
            .WithPassword("hemou_test_pw")
            .Build();
        await plainContainer.StartAsync();

        var checker = new DatabasePreflightChecker(
            Options.Create(new DatabaseOptions { Hemou = plainContainer.GetConnectionString() }),
            Options.Create(new DatabaseSafetyOptions { ExpectedPgMajorVersion = 17, RequirePgVector = true }),
            Options.Create(new DeploymentOptions { Mode = DeploymentMode.Local }));

        var ex = Assert.Throws<InvalidOperationException>(() => checker.EnsureValid());
        Assert.Contains("pgvector", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Preflight_VersionMismatch_IsRejected()
    {
        var checker = new DatabasePreflightChecker(
            Options.Create(new DatabaseOptions { Hemou = postgres.ConnectionString }),
            Options.Create(new DatabaseSafetyOptions { ExpectedPgMajorVersion = 16, RequirePgVector = true }),
            Options.Create(new DeploymentOptions { Mode = DeploymentMode.Local }));

        var ex = Assert.Throws<InvalidOperationException>(() => checker.EnsureValid());
        Assert.Contains("major version", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Preflight_RequireTlsWithoutSsl_IsRejected()
    {
        var checker = new DatabasePreflightChecker(
            Options.Create(new DatabaseOptions { Hemou = postgres.ConnectionString }),
            Options.Create(new DatabaseSafetyOptions { ExpectedPgMajorVersion = 17, RequirePgVector = true, RequireTls = true }),
            Options.Create(new DeploymentOptions { Mode = DeploymentMode.Local }));

        var ex = Assert.Throws<InvalidOperationException>(() => checker.EnsureValid());
        Assert.Contains("TLS/SSL", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Preflight_ProductionMode_RejectsSuperuserAndAcceptsNonSuperuserRole()
    {
        var superChecker = new DatabasePreflightChecker(
            Options.Create(new DatabaseOptions { Hemou = postgres.ConnectionString }),
            Options.Create(new DatabaseSafetyOptions { ExpectedPgMajorVersion = 17, RequirePgVector = true, RequireTls = false }),
            Options.Create(new DeploymentOptions { Mode = DeploymentMode.Production }));

        var superResult = superChecker.Check();
        Assert.True(superResult.IsSuperuser);
        Assert.Contains(superResult.Violations, v => v.Contains("superuser", StringComparison.OrdinalIgnoreCase));

        var roleName = $"hemou_app_{Guid.NewGuid():N}"[..24];
        const string rolePw = "hemou_nonsuper_pw_123";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE ROLE {roleName} LOGIN PASSWORD '{rolePw}' NOSUPERUSER;");
        }

        var nonSuperConnStr = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Username = roleName,
            Password = rolePw
        }.ConnectionString;

        var nonSuperChecker = new DatabasePreflightChecker(
            Options.Create(new DatabaseOptions { Hemou = nonSuperConnStr }),
            Options.Create(new DatabaseSafetyOptions { ExpectedPgMajorVersion = 17, RequirePgVector = true, RequireTls = false }),
            Options.Create(new DeploymentOptions { Mode = DeploymentMode.Production }));

        var nonSuperResult = nonSuperChecker.Check();
        Assert.False(nonSuperResult.IsSuperuser);
        Assert.DoesNotContain(nonSuperResult.Violations, v => v.Contains("superuser", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BackupGate_PendingScriptsWithMissingMarker_ThrowsPointingToRunbook()
    {
        Directory.CreateDirectory(_tempDir);
        var markerPath = Path.Combine(_tempDir, "missing.marker.json");
        var gate = new PreMigrationBackupGate(
            Options.Create(new DatabaseSafetyOptions
            {
                PreMigrationBackupRequired = true,
                PreMigrationBackupMarkerPath = markerPath,
                PreMigrationBackupMaxAgeMinutes = 60
            }),
            TimeProvider.System);

        var ex = Assert.Throws<InvalidOperationException>(() => gate.Validate(hasPendingScripts: true));
        Assert.Contains("docs/runbooks/deploy.md", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BackupGate_PendingScriptsWithStaleMarker_ThrowsPointingToRunbook()
    {
        Directory.CreateDirectory(_tempDir);
        var markerPath = Path.Combine(_tempDir, "stale.marker.json");
        var staleTime = DateTimeOffset.UtcNow.AddMinutes(-120);
        File.WriteAllText(
            markerPath,
            $$"""{"completedAtUtc":"{{staleTime:O}}","sha256":"abc123","target":"local"}""");

        var gate = new PreMigrationBackupGate(
            Options.Create(new DatabaseSafetyOptions
            {
                PreMigrationBackupRequired = true,
                PreMigrationBackupMarkerPath = markerPath,
                PreMigrationBackupMaxAgeMinutes = 60
            }),
            TimeProvider.System);

        var ex = Assert.Throws<InvalidOperationException>(() => gate.Validate(hasPendingScripts: true));
        Assert.Contains("docs/runbooks/deploy.md", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void BackupGate_PendingScriptsWithFreshMarker_Passes()
    {
        Directory.CreateDirectory(_tempDir);
        var markerPath = Path.Combine(_tempDir, "fresh.marker.json");
        var now = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        File.WriteAllText(
            markerPath,
            $$"""{"completedAtUtc":"{{now.AddMinutes(-5):O}}","sha256":"abc123","target":"local"}""");

        var gate = new PreMigrationBackupGate(
            Options.Create(new DatabaseSafetyOptions
            {
                PreMigrationBackupRequired = true,
                PreMigrationBackupMarkerPath = markerPath,
                PreMigrationBackupMaxAgeMinutes = 60
            }),
            new FixedTimeProvider(now));

        var ex = Record.Exception(() => gate.Validate(hasPendingScripts: true));
        Assert.Null(ex);
    }

    [Fact]
    public void BackupGate_NoPendingScripts_PassesWithoutMarker()
    {
        Directory.CreateDirectory(_tempDir);
        var markerPath = Path.Combine(_tempDir, "nonexistent.marker.json");
        var gate = new PreMigrationBackupGate(
            Options.Create(new DatabaseSafetyOptions
            {
                PreMigrationBackupRequired = true,
                PreMigrationBackupMarkerPath = markerPath,
                PreMigrationBackupMaxAgeMinutes = 60
            }),
            TimeProvider.System);

        var ex = Record.Exception(() => gate.Validate(hasPendingScripts: false));
        Assert.Null(ex);
    }

    [Fact]
    public async Task Migrations_RunTwiceWithBackupGateEnabled_SecondRunIsIdempotentNoOp()
    {
        var dbName = $"hemou_idempotent_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{dbName}\";");
        }

        var connStr = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = dbName }.ConnectionString;
        var dbOpts = Options.Create(new DatabaseOptions { Hemou = connStr });
        var safetyWithoutGate = Options.Create(new DatabaseSafetyOptions { PreMigrationBackupRequired = false });
        var deployLocal = Options.Create(new DeploymentOptions { Mode = DeploymentMode.Local });

        var firstRunner = new DbMigrationRunner(
            dbOpts,
            NullLogger<DbMigrationRunner>.Instance,
            new DatabasePreflightChecker(dbOpts, safetyWithoutGate, deployLocal),
            new PreMigrationBackupGate(safetyWithoutGate, TimeProvider.System));
        firstRunner.RunMigrations();

        var safetyWithGate = Options.Create(new DatabaseSafetyOptions
        {
            PreMigrationBackupRequired = true,
            PreMigrationBackupMarkerPath = Path.Combine(_tempDir, "missing.json")
        });
        var secondRunner = new DbMigrationRunner(
            dbOpts,
            NullLogger<DbMigrationRunner>.Instance,
            new DatabasePreflightChecker(dbOpts, safetyWithGate, deployLocal),
            new PreMigrationBackupGate(safetyWithGate, TimeProvider.System));

        var ex = Record.Exception(() => secondRunner.RunMigrations());
        Assert.Null(ex);
    }

    [Fact]
    public async Task OpsMetrics_RefreshAndFailureCounter_EmitExpectedMeters()
    {
        var dbName = $"hemou_opsmetrics_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{dbName}\";");
        }

        var connStr = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = dbName }.ConnectionString;
        var dbOpts = Options.Create(new DatabaseOptions { Hemou = connStr });
        var safetyOpts = Options.Create(new DatabaseSafetyOptions());
        var deployOpts = Options.Create(new DeploymentOptions());
        new DbMigrationRunner(
            dbOpts,
            NullLogger<DbMigrationRunner>.Instance,
            new DatabasePreflightChecker(dbOpts, safetyOpts, deployOpts),
            new PreMigrationBackupGate(safetyOpts, TimeProvider.System)).RunMigrations();

        await using var dataSource = new NpgsqlDataSourceBuilder(connStr).Build();
        var connFactory = new NpgsqlConnectionFactory(dataSource);
        using var opsMetrics = new OpsMetrics(connFactory, NullLogger<OpsMetrics>.Instance);

        var recorded = new Dictionary<string, long>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == ObservabilityConstants.MeterName)
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
        {
            recorded[instrument.Name] = measurement;
        });
        listener.Start();

        await opsMetrics.RefreshAsync(CancellationToken.None);
        opsMetrics.RecordIngestionJobFailed();
        listener.RecordObservableInstruments();

        Assert.True(recorded.ContainsKey("hemou.outbox.pending_messages"));
        Assert.True(recorded.ContainsKey("hemou.ingestion.jobs_pending"));
        Assert.Equal(1L, recorded["hemou.ingestion.jobs_failed"]);
    }

    [Fact]
    public async Task Migrations_ConcurrentRunnersAgainstOneDatabase_BothCompleteAndApplyEachScriptOnce()
    {
        var dbName = $"hemou_concurrent_mig_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{dbName}\";");
        }

        var connStr = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = dbName }.ConnectionString;
        var dbOpts = Options.Create(new DatabaseOptions { Hemou = connStr });
        var safetyOpts = Options.Create(new DatabaseSafetyOptions { PreMigrationBackupRequired = false });
        var deployLocal = Options.Create(new DeploymentOptions { Mode = DeploymentMode.Local });

        var runner1 = new DbMigrationRunner(
            dbOpts,
            NullLogger<DbMigrationRunner>.Instance,
            new DatabasePreflightChecker(dbOpts, safetyOpts, deployLocal),
            new PreMigrationBackupGate(safetyOpts, TimeProvider.System));
        var runner2 = new DbMigrationRunner(
            dbOpts,
            NullLogger<DbMigrationRunner>.Instance,
            new DatabasePreflightChecker(dbOpts, safetyOpts, deployLocal),
            new PreMigrationBackupGate(safetyOpts, TimeProvider.System));

        using var startGate = new Barrier(2);
        var t1 = Task.Run(() =>
        {
            startGate.SignalAndWait();
            runner1.RunMigrations();
        });
        var t2 = Task.Run(() =>
        {
            startGate.SignalAndWait();
            runner2.RunMigrations();
        });

        await Task.WhenAll(t1, t2);

        await using var verifyConn = new NpgsqlConnection(connStr);
        await verifyConn.OpenAsync();
        var scriptCounts = (await verifyConn.QueryAsync<(string ScriptName, long ApplyCount)>(
            """
            SELECT scriptname AS ScriptName, COUNT(*) AS ApplyCount
            FROM hemou_meta.schemaversions
            GROUP BY scriptname;
            """)).ToList();

        Assert.NotEmpty(scriptCounts);
        Assert.All(scriptCounts, row => Assert.Equal(1L, row.ApplyCount));
    }

    [Fact]
    public async Task Migrations_MaxPoolSizeOne_SucceedsWithoutPoolStarvationOrDeadlock()
    {
        var dbName = $"hemou_pool1_mig_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{dbName}\";");
        }

        var connStr = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = dbName,
            MaxPoolSize = 1,
            Timeout = 5
        }.ConnectionString;

        var dbOpts = Options.Create(new DatabaseOptions { Hemou = connStr });
        var safetyOpts = Options.Create(new DatabaseSafetyOptions { PreMigrationBackupRequired = false });
        var deployLocal = Options.Create(new DeploymentOptions { Mode = DeploymentMode.Local });

        var runner = new DbMigrationRunner(
            dbOpts,
            NullLogger<DbMigrationRunner>.Instance,
            new DatabasePreflightChecker(dbOpts, safetyOpts, deployLocal),
            new PreMigrationBackupGate(safetyOpts, TimeProvider.System));

        var ex = Record.Exception(() => runner.RunMigrations());
        Assert.Null(ex);

        await using var verifyConn = new NpgsqlConnection(connStr);
        await verifyConn.OpenAsync();
        var appliedCount = await verifyConn.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM hemou_meta.schemaversions;");
        Assert.True(appliedCount > 0);
    }

    [Fact]
    public async Task Migrations_WhenAnotherSessionHoldsAdvisoryLock_BlocksUntilReleasedThenAppliesOnce()
    {
        var dbName = $"hemou_block_mig_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{dbName}\";");
        }

        var connStr = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = dbName }.ConnectionString;
        var dbOpts = Options.Create(new DatabaseOptions { Hemou = connStr });
        var safetyOpts = Options.Create(new DatabaseSafetyOptions { PreMigrationBackupRequired = false });
        var deployLocal = Options.Create(new DeploymentOptions { Mode = DeploymentMode.Local });

        var runner = new DbMigrationRunner(
            dbOpts,
            NullLogger<DbMigrationRunner>.Instance,
            new DatabasePreflightChecker(dbOpts, safetyOpts, deployLocal),
            new PreMigrationBackupGate(safetyOpts, TimeProvider.System));

        await using var holderConn = new NpgsqlConnection(connStr);
        await holderConn.OpenAsync();
        await holderConn.ExecuteAsync(
            "SELECT pg_advisory_lock(@LockKey);",
            new { LockKey = AdvisoryLockKeys.DbMigrations });

        Task migrationTask;
        try
        {
            migrationTask = Task.Run(() => runner.RunMigrations());

            await using var observerConn = new NpgsqlConnection(connStr);
            await observerConn.OpenAsync();
            var waiterObserved = false;
            var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while (DateTimeOffset.UtcNow < deadline)
            {
                var waiters = await observerConn.ExecuteScalarAsync<long>(
                    """
                    SELECT COUNT(*)
                    FROM pg_locks
                    WHERE locktype = 'advisory'
                      AND NOT granted;
                    """);
                if (waiters > 0)
                {
                    waiterObserved = true;
                    break;
                }

                await Task.Delay(50);
            }

            Assert.True(waiterObserved, "Expected migration runner to wait on PostgreSQL advisory lock.");
            var completedWhileLocked = await Task.WhenAny(migrationTask, Task.Delay(300)) == migrationTask;
            Assert.False(completedWhileLocked, "Migration runner completed while another session still held the advisory lock.");
        }
        finally
        {
            await holderConn.ExecuteAsync(
                "SELECT pg_advisory_unlock(@LockKey);",
                new { LockKey = AdvisoryLockKeys.DbMigrations });
        }

        await migrationTask.WaitAsync(TimeSpan.FromSeconds(30));

        await using var verifyConn = new NpgsqlConnection(connStr);
        await verifyConn.OpenAsync();
        var scriptCounts = (await verifyConn.QueryAsync<(string ScriptName, long ApplyCount)>(
            """
            SELECT scriptname AS ScriptName, COUNT(*) AS ApplyCount
            FROM hemou_meta.schemaversions
            GROUP BY scriptname;
            """)).ToList();

        Assert.NotEmpty(scriptCounts);
        Assert.All(scriptCounts, row => Assert.Equal(1L, row.ApplyCount));
    }

    [Fact]
    public async Task ExistingPostgresConnectionManager_FailedScriptRollsBackPartialSchemaAndJournal_WhileEarlierScriptStaysCommittedAndLockReleases()
    {
        var dbName = $"hemou_rollback_mig_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{dbName}\";");
        }

        var connStr = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = dbName }.ConnectionString;
        var lockConnStr = new NpgsqlConnectionStringBuilder(connStr) { Pooling = false }.ConnectionString;

        await using (var lockConn = new NpgsqlConnection(lockConnStr))
        {
            await lockConn.OpenAsync();
            await lockConn.ExecuteAsync("SET idle_session_timeout = 0;");
            await lockConn.ExecuteAsync(
                "SELECT pg_advisory_lock(@LockKey);",
                new { LockKey = AdvisoryLockKeys.DbMigrations });
            try
            {
                await lockConn.ExecuteAsync("CREATE SCHEMA IF NOT EXISTS hemou_meta;");

                var connectionManager = new ExistingPostgresConnectionManager(lockConn, connStr);
                var upgrader = DeployChanges.To
                    .PostgresqlDatabase(connectionManager)
                    .WithScripts(
                        new SqlScript("0001_ok.sql", "CREATE TABLE hemou_meta.rollback_test_ok (id int);"),
                        new SqlScript("0002_fail.sql", "CREATE TABLE hemou_meta.rollback_test_bad (id int); SELECT 1 / 0;"))
                    .JournalToPostgresqlTable("hemou_meta", "schemaversions")
                    .WithTransactionPerScript()
                    .LogToNowhere()
                    .Build();

                var result = upgrader.PerformUpgrade();
                Assert.False(result.Successful);
            }
            finally
            {
                await lockConn.ExecuteAsync(
                    "SELECT pg_advisory_unlock(@LockKey);",
                    new { LockKey = AdvisoryLockKeys.DbMigrations });
            }
        }

        await using var verifyConn = new NpgsqlConnection(connStr);
        await verifyConn.OpenAsync();

        var lockAcquiredByOtherSession = await verifyConn.ExecuteScalarAsync<bool>(
            "SELECT pg_try_advisory_lock(@LockKey);",
            new { LockKey = AdvisoryLockKeys.DbMigrations });
        Assert.True(lockAcquiredByOtherSession);
        await verifyConn.ExecuteAsync(
            "SELECT pg_advisory_unlock(@LockKey);",
            new { LockKey = AdvisoryLockKeys.DbMigrations });

        var okTable = await verifyConn.ExecuteScalarAsync<string?>(
            "SELECT to_regclass('hemou_meta.rollback_test_ok')::text;");
        var badTable = await verifyConn.ExecuteScalarAsync<string?>(
            "SELECT to_regclass('hemou_meta.rollback_test_bad')::text;");
        Assert.NotNull(okTable);
        Assert.Null(badTable);

        var appliedScripts = (await verifyConn.QueryAsync<string>(
            "SELECT scriptname FROM hemou_meta.schemaversions;")).ToArray();
        Assert.Contains("0001_ok.sql", appliedScripts);
        Assert.DoesNotContain("0002_fail.sql", appliedScripts);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}

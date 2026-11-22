using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace Hemou.MockInternalApi;

public sealed class SqliteEnterpriseStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _connectionString;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public SqliteEnterpriseStore(
        IOptions<MockInternalApiStorageOptions> storageOptions,
        MockEnterpriseCatalog seedCatalog)
    {
        var dbPath = storageOptions.Value.DatabasePath;
        var directory = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true
        }.ToString();

        InitializeAndSeed(seedCatalog);
    }

    public async Task<VersionedRecord<AssetRecord>?> GetAssetAsync(string tag, CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT tag, name, category, location, status, manufacturer, design_pressure, flow_capacity, last_inspected, version
            FROM assets
            WHERE lower(tag) = lower(@tag)
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@tag", tag.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        var record = new AssetRecord(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            reader.GetString(6),
            reader.GetString(7),
            DateOnly.Parse(reader.GetString(8)));
        var etag = FormatETag(reader.GetInt32(9));
        return new VersionedRecord<AssetRecord>(record, etag);
    }

    public async Task<VersionedRecord<IReadOnlyList<WorkOrderRecord>>> ListWorkOrdersAsync(
        string? assetTag,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        if (string.IsNullOrWhiteSpace(assetTag))
        {
            cmd.CommandText =
                """
                SELECT id, asset_tag, title, priority, status, assigned_team, due_date, version
                FROM work_orders
                ORDER BY id;
                """;
        }
        else
        {
            cmd.CommandText =
                """
                SELECT id, asset_tag, title, priority, status, assigned_team, due_date, version
                FROM work_orders
                WHERE lower(asset_tag) = lower(@assetTag)
                ORDER BY id;
                """;
            cmd.Parameters.AddWithValue("@assetTag", assetTag.Trim());
        }

        var list = new List<WorkOrderRecord>();
        var maxVersion = 1;
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(ReadWorkOrder(reader));
            var v = reader.GetInt32(7);
            if (v > maxVersion)
                maxVersion = v;
        }

        return new VersionedRecord<IReadOnlyList<WorkOrderRecord>>(list, FormatETag(maxVersion));
    }

    public async Task<VersionedRecord<WorkOrderRecord>?> GetWorkOrderAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT id, asset_tag, title, priority, status, assigned_team, due_date, version
            FROM work_orders
            WHERE lower(id) = lower(@id)
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@id", id.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        return new VersionedRecord<WorkOrderRecord>(ReadWorkOrder(reader), FormatETag(reader.GetInt32(7)));
    }

    public async Task<VersionedRecord<ChangeRequestRecord>?> GetChangeRequestAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await OpenConnectionAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT id, asset_tag, title, status, requested_by, summary, created_date, version
            FROM change_requests
            WHERE lower(id) = lower(@id)
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@id", id.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        var record = new ChangeRequestRecord(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            DateOnly.Parse(reader.GetString(6)));
        return new VersionedRecord<ChangeRequestRecord>(record, FormatETag(reader.GetInt32(7)));
    }

    public async Task<StoredWriteResult> CreateChangeRequestAsync(
        string idempotencyKey,
        CreateChangeRequestBody body,
        string callerSubject,
        CancellationToken cancellationToken = default)
    {
        const string operation = "POST /change-requests";
        var canonical = JsonSerializer.Serialize(new
        {
            assetTag = body.AssetTag.Trim(),
            requestedBy = body.RequestedBy?.Trim(),
            summary = body.Summary.Trim(),
            title = body.Title.Trim()
        }, JsonOptions);
        var payloadHash = ComputePayloadHash(operation, "change-requests", canonical);
        var requestedBy = string.IsNullOrWhiteSpace(body.RequestedBy) ? callerSubject : body.RequestedBy.Trim();

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var conn = await OpenConnectionAsync(cancellationToken);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken);

            var existing = await TryGetIdempotencyRecordAsync(conn, tx, idempotencyKey, cancellationToken);
            if (existing is not null)
            {
                if (!string.Equals(existing.Operation, operation, StringComparison.Ordinal) ||
                    !string.Equals(existing.PayloadHash, payloadHash, StringComparison.Ordinal))
                {
                    return CreateConflictResult();
                }

                return new StoredWriteResult(existing.StatusCode, existing.ResponseJson, existing.ETag);
            }

            var nextNumber = await GetNextChangeRequestNumberAsync(conn, tx, cancellationToken);
            var newId = $"CR-{nextNumber}";
            var createdDate = DateOnly.FromDateTime(DateTime.UtcNow);
            var record = new ChangeRequestRecord(
                newId,
                body.AssetTag.Trim(),
                body.Title.Trim(),
                "PendingApproval",
                requestedBy,
                body.Summary.Trim(),
                createdDate);

            await using (var insertCmd = conn.CreateCommand())
            {
                insertCmd.Transaction = tx;
                insertCmd.CommandText =
                    """
                    INSERT INTO change_requests (id, asset_tag, title, status, requested_by, summary, created_date, version)
                    VALUES (@id, @assetTag, @title, @status, @requestedBy, @summary, @createdDate, 1);
                    """;
                insertCmd.Parameters.AddWithValue("@id", record.Id);
                insertCmd.Parameters.AddWithValue("@assetTag", record.AssetTag);
                insertCmd.Parameters.AddWithValue("@title", record.Title);
                insertCmd.Parameters.AddWithValue("@status", record.Status);
                insertCmd.Parameters.AddWithValue("@requestedBy", record.RequestedBy);
                insertCmd.Parameters.AddWithValue("@summary", record.Summary);
                insertCmd.Parameters.AddWithValue("@createdDate", record.CreatedDate.ToString("yyyy-MM-dd"));
                await insertCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            var responseJson = JsonSerializer.Serialize(record, JsonOptions);
            var etag = FormatETag(1);
            await InsertIdempotencyRecordAsync(conn, tx, idempotencyKey, operation, payloadHash, 201, responseJson, etag, cancellationToken);
            await tx.CommitAsync(cancellationToken);

            return new StoredWriteResult(201, responseJson, etag);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<StoredWriteResult> UpdateWorkOrderAsync(
        string id,
        string idempotencyKey,
        string ifMatchETag,
        PatchWorkOrderBody body,
        CancellationToken cancellationToken = default)
    {
        var normalizedId = id.Trim();
        var operation = $"PATCH /work-orders/{normalizedId.ToUpperInvariant()}";
        var canonical = JsonSerializer.Serialize(new
        {
            assignedTeam = body.AssignedTeam?.Trim(),
            dueDate = body.DueDate?.ToString("yyyy-MM-dd"),
            priority = body.Priority?.Trim(),
            status = body.Status?.Trim(),
            title = body.Title?.Trim()
        }, JsonOptions);
        var payloadHash = ComputePayloadHash(operation, normalizedId.ToUpperInvariant(), canonical);

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await using var conn = await OpenConnectionAsync(cancellationToken);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken);

            var existing = await TryGetIdempotencyRecordAsync(conn, tx, idempotencyKey, cancellationToken);
            if (existing is not null)
            {
                if (!string.Equals(existing.Operation, operation, StringComparison.Ordinal) ||
                    !string.Equals(existing.PayloadHash, payloadHash, StringComparison.Ordinal))
                {
                    return CreateConflictResult();
                }

                return new StoredWriteResult(existing.StatusCode, existing.ResponseJson, existing.ETag);
            }

            WorkOrderRecord? current = null;
            var currentVersion = 0;
            await using (var selectCmd = conn.CreateCommand())
            {
                selectCmd.Transaction = tx;
                selectCmd.CommandText =
                    """
                    SELECT id, asset_tag, title, priority, status, assigned_team, due_date, version
                    FROM work_orders
                    WHERE lower(id) = lower(@id)
                    LIMIT 1;
                    """;
                selectCmd.Parameters.AddWithValue("@id", normalizedId);
                await using var reader = await selectCmd.ExecuteReaderAsync(cancellationToken);
                if (await reader.ReadAsync(cancellationToken))
                {
                    current = ReadWorkOrder(reader);
                    currentVersion = reader.GetInt32(7);
                }
            }

            if (current is null)
            {
                return new StoredWriteResult(
                    404,
                    JsonSerializer.Serialize(new { title = "Not Found", status = 404, detail = $"Work order '{normalizedId}' was not found." }, JsonOptions),
                    null);
            }

            var currentETag = FormatETag(currentVersion);
            if (!string.Equals(ifMatchETag.Trim(), currentETag, StringComparison.Ordinal))
            {
                return new StoredWriteResult(
                    412,
                    JsonSerializer.Serialize(new { title = "Precondition Failed", status = 412, detail = $"ETag mismatch. Expected '{currentETag}'." }, JsonOptions),
                    currentETag);
            }

            var updated = new WorkOrderRecord(
                current.Id,
                current.AssetTag,
                string.IsNullOrWhiteSpace(body.Title) ? current.Title : body.Title.Trim(),
                string.IsNullOrWhiteSpace(body.Priority) ? current.Priority : body.Priority.Trim(),
                string.IsNullOrWhiteSpace(body.Status) ? current.Status : body.Status.Trim(),
                string.IsNullOrWhiteSpace(body.AssignedTeam) ? current.AssignedTeam : body.AssignedTeam.Trim(),
                body.DueDate ?? current.DueDate);

            var nextVersion = currentVersion + 1;
            await using (var updateCmd = conn.CreateCommand())
            {
                updateCmd.Transaction = tx;
                updateCmd.CommandText =
                    """
                    UPDATE work_orders
                    SET title = @title,
                        priority = @priority,
                        status = @status,
                        assigned_team = @assignedTeam,
                        due_date = @dueDate,
                        version = @nextVersion
                    WHERE id = @id AND version = @currentVersion;
                    """;
                updateCmd.Parameters.AddWithValue("@title", updated.Title);
                updateCmd.Parameters.AddWithValue("@priority", updated.Priority);
                updateCmd.Parameters.AddWithValue("@status", updated.Status);
                updateCmd.Parameters.AddWithValue("@assignedTeam", updated.AssignedTeam);
                updateCmd.Parameters.AddWithValue("@dueDate", updated.DueDate.ToString("yyyy-MM-dd"));
                updateCmd.Parameters.AddWithValue("@nextVersion", nextVersion);
                updateCmd.Parameters.AddWithValue("@id", current.Id);
                updateCmd.Parameters.AddWithValue("@currentVersion", currentVersion);
                await updateCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            var responseJson = JsonSerializer.Serialize(updated, JsonOptions);
            var nextETag = FormatETag(nextVersion);
            await InsertIdempotencyRecordAsync(conn, tx, idempotencyKey, operation, payloadHash, 200, responseJson, nextETag, cancellationToken);
            await tx.CommitAsync(cancellationToken);

            return new StoredWriteResult(200, responseJson, nextETag);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private void InitializeAndSeed(MockEnterpriseCatalog seedCatalog)
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        using (var pragmaCmd = conn.CreateCommand())
        {
            pragmaCmd.CommandText = "PRAGMA journal_mode=WAL;";
            pragmaCmd.ExecuteNonQuery();
        }

        using var tx = conn.BeginTransaction();
        using (var ddlCmd = conn.CreateCommand())
        {
            ddlCmd.Transaction = tx;
            ddlCmd.CommandText =
                """
                CREATE TABLE IF NOT EXISTS assets (
                    tag TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    category TEXT NOT NULL,
                    location TEXT NOT NULL,
                    status TEXT NOT NULL,
                    manufacturer TEXT NOT NULL,
                    design_pressure TEXT NOT NULL,
                    flow_capacity TEXT NOT NULL,
                    last_inspected TEXT NOT NULL,
                    version INTEGER NOT NULL DEFAULT 1
                );

                CREATE TABLE IF NOT EXISTS work_orders (
                    id TEXT PRIMARY KEY,
                    asset_tag TEXT NOT NULL,
                    title TEXT NOT NULL,
                    priority TEXT NOT NULL,
                    status TEXT NOT NULL,
                    assigned_team TEXT NOT NULL,
                    due_date TEXT NOT NULL,
                    version INTEGER NOT NULL DEFAULT 1
                );

                CREATE TABLE IF NOT EXISTS change_requests (
                    id TEXT PRIMARY KEY,
                    asset_tag TEXT NOT NULL,
                    title TEXT NOT NULL,
                    status TEXT NOT NULL,
                    requested_by TEXT NOT NULL,
                    summary TEXT NOT NULL,
                    created_date TEXT NOT NULL,
                    version INTEGER NOT NULL DEFAULT 1
                );

                CREATE TABLE IF NOT EXISTS idempotency_records (
                    idempotency_key TEXT PRIMARY KEY,
                    operation TEXT NOT NULL,
                    payload_hash TEXT NOT NULL,
                    status_code INTEGER NOT NULL,
                    response_json TEXT NOT NULL,
                    etag TEXT NULL,
                    created_at TEXT NOT NULL
                );
                """;
            ddlCmd.ExecuteNonQuery();
        }

        long existingAssets;
        using (var countCmd = conn.CreateCommand())
        {
            countCmd.Transaction = tx;
            countCmd.CommandText = "SELECT COUNT(*) FROM assets;";
            existingAssets = (long)(countCmd.ExecuteScalar() ?? 0L);
        }

        if (existingAssets == 0)
        {
            foreach (var asset in seedCatalog.ListAllAssets())
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText =
                    """
                    INSERT INTO assets (tag, name, category, location, status, manufacturer, design_pressure, flow_capacity, last_inspected, version)
                    VALUES (@tag, @name, @category, @location, @status, @manufacturer, @designPressure, @flowCapacity, @lastInspected, 1);
                    """;
                cmd.Parameters.AddWithValue("@tag", asset.Tag);
                cmd.Parameters.AddWithValue("@name", asset.Name);
                cmd.Parameters.AddWithValue("@category", asset.Category);
                cmd.Parameters.AddWithValue("@location", asset.Area);
                cmd.Parameters.AddWithValue("@status", asset.Status);
                cmd.Parameters.AddWithValue("@manufacturer", asset.Manufacturer);
                cmd.Parameters.AddWithValue("@designPressure", asset.DesignPressure);
                cmd.Parameters.AddWithValue("@flowCapacity", asset.DesignFlowRate);
                cmd.Parameters.AddWithValue("@lastInspected", asset.LastInspectionDate.ToString("yyyy-MM-dd"));
                cmd.ExecuteNonQuery();
            }

            foreach (var wo in seedCatalog.ListWorkOrders(null))
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText =
                    """
                    INSERT INTO work_orders (id, asset_tag, title, priority, status, assigned_team, due_date, version)
                    VALUES (@id, @assetTag, @title, @priority, @status, @assignedTeam, @dueDate, 1);
                    """;
                cmd.Parameters.AddWithValue("@id", wo.Id);
                cmd.Parameters.AddWithValue("@assetTag", wo.AssetTag);
                cmd.Parameters.AddWithValue("@title", wo.Title);
                cmd.Parameters.AddWithValue("@priority", wo.Priority);
                cmd.Parameters.AddWithValue("@status", wo.Status);
                cmd.Parameters.AddWithValue("@assignedTeam", wo.AssignedTeam);
                cmd.Parameters.AddWithValue("@dueDate", wo.DueDate.ToString("yyyy-MM-dd"));
                cmd.ExecuteNonQuery();
            }

            foreach (var cr in seedCatalog.ListAllChangeRequests())
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText =
                    """
                    INSERT INTO change_requests (id, asset_tag, title, status, requested_by, summary, created_date, version)
                    VALUES (@id, @assetTag, @title, @status, @requestedBy, @summary, @createdDate, 1);
                    """;
                cmd.Parameters.AddWithValue("@id", cr.Id);
                cmd.Parameters.AddWithValue("@assetTag", cr.AssetTag);
                cmd.Parameters.AddWithValue("@title", cr.Title);
                cmd.Parameters.AddWithValue("@status", cr.Status);
                cmd.Parameters.AddWithValue("@requestedBy", cr.RequestedBy);
                cmd.Parameters.AddWithValue("@summary", cr.Summary);
                cmd.Parameters.AddWithValue("@createdDate", cr.CreatedDate.ToString("yyyy-MM-dd"));
                cmd.ExecuteNonQuery();
            }
        }

        tx.Commit();
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(cancellationToken);
        return conn;
    }

    private static string FormatETag(int version) => $"\"v{version}\"";

    private static WorkOrderRecord ReadWorkOrder(SqliteDataReader reader) =>
        new(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            DateOnly.Parse(reader.GetString(6)));

    private static string ComputePayloadHash(string operation, string target, string canonicalJson)
    {
        var input = $"{operation}|{target}|{canonicalJson}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(bytes);
    }

    private static StoredWriteResult CreateConflictResult() =>
        new(
            422,
            JsonSerializer.Serialize(
                new
                {
                    title = "Unprocessable Entity",
                    status = 422,
                    detail = "Idempotency-Key was already used with a different operation or payload."
                },
                JsonOptions),
            null);

    private static async Task<IdempotencyEntry?> TryGetIdempotencyRecordAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            SELECT operation, payload_hash, status_code, response_json, etag
            FROM idempotency_records
            WHERE idempotency_key = @key
            LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("@key", idempotencyKey.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return null;

        return new IdempotencyEntry(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetInt32(2),
            reader.GetString(3),
            reader.IsDBNull(4) ? null : reader.GetString(4));
    }

    private static async Task<int> GetNextChangeRequestNumberAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id FROM change_requests;";
        var max = 500;
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var id = reader.GetString(0);
            if (id.StartsWith("CR-", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(id[3..], out var num) &&
                num > max)
            {
                max = num;
            }
        }

        return max + 1;
    }

    private static async Task InsertIdempotencyRecordAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string idempotencyKey,
        string operation,
        string payloadHash,
        int statusCode,
        string responseJson,
        string? etag,
        CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            INSERT INTO idempotency_records (idempotency_key, operation, payload_hash, status_code, response_json, etag, created_at)
            VALUES (@key, @op, @hash, @status, @json, @etag, @createdAt);
            """;
        cmd.Parameters.AddWithValue("@key", idempotencyKey.Trim());
        cmd.Parameters.AddWithValue("@op", operation);
        cmd.Parameters.AddWithValue("@hash", payloadHash);
        cmd.Parameters.AddWithValue("@status", statusCode);
        cmd.Parameters.AddWithValue("@json", responseJson);
        cmd.Parameters.AddWithValue("@etag", (object?)etag ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@createdAt", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }
}

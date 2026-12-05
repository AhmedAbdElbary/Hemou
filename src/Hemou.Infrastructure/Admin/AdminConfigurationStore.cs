using System.Diagnostics;
using System.Text.Json;
using Dapper;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Intelligence;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Caching;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Hemou.Infrastructure.Knowledge.Ocr;
using Hemou.Infrastructure.Knowledge.Parsing;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.Admin;

public sealed class AdminConfigurationStore(
    NpgsqlDataSource dataSource,
    IConfiguration configuration,
    IIngestionSourceRegistry sourceRegistry,
    IOptions<FormatRegistryOptions> formatOptions,
    IDocumentTypeRegistry docTypeRegistry,
    IOptions<IndexProfileOptions> indexProfileOptions,
    IOptions<AiProviderOptions> aiOptions,
    IOptions<OcrOptions> ocrOptions,
    IOptions<ParsingOptions> parsingOptions,
    IOptions<IngestionOptions> ingestionOptions,
    IOptions<CachingOptions> cachingOptions,
    IIngestionWakeupSignal wakeupSignal)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<AdminSourceDto>> ListSourcesAsync(CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = (await conn.QueryAsync<SourceRow>(new CommandDefinition(
            "SELECT name, kind, root_path AS RootPath, index_profile AS IndexProfile, allowed_principals AS AllowedPrincipals, enabled, updated_at AS UpdatedAt FROM hemou_meta.admin_sources ORDER BY name;",
            cancellationToken: ct))).ToList();

        if (rows.Count > 0)
        {
            return rows.Select(r => new AdminSourceDto(
                r.Name, r.Kind, r.RootPath, r.IndexProfile, r.AllowedPrincipals, r.Enabled, r.UpdatedAt)).ToArray();
        }

        return sourceRegistry.List()
            .Select(s => new AdminSourceDto(
                s.Name, s.Kind.ToString(), s.RootPath, s.IndexProfile, s.AllowedPrincipals.ToArray(), true, DateTimeOffset.UtcNow))
            .ToArray();
    }

    public async Task<AdminSourceDto> UpsertSourceAsync(
        string name,
        AdminSourceDto dto,
        string actorPrincipal,
        CancellationToken ct,
        Func<NpgsqlConnection, NpgsqlTransaction, Task>? beforeCommitHook = null)
    {
        var now = DateTimeOffset.UtcNow;
        var principals = dto.AllowedPrincipals.ToArray();

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO hemou_meta.admin_sources (name, kind, root_path, index_profile, allowed_principals, enabled, updated_at)
            VALUES (@Name, @Kind, @RootPath, @IndexProfile, @AllowedPrincipals, @Enabled, @Now)
            ON CONFLICT (name) DO UPDATE SET
                kind = EXCLUDED.kind,
                root_path = EXCLUDED.root_path,
                index_profile = EXCLUDED.index_profile,
                allowed_principals = EXCLUDED.allowed_principals,
                enabled = EXCLUDED.enabled,
                updated_at = EXCLUDED.updated_at;
            """,
            new { Name = name, dto.Kind, dto.RootPath, dto.IndexProfile, AllowedPrincipals = principals, dto.Enabled, Now = now },
            tx,
            cancellationToken: ct));

        await EnqueueAuditOutboxAsync(conn, tx, actorPrincipal, "AdminSourceUpserted", $"source:{name}", principals.Length, now, ct);

        if (beforeCommitHook is not null)
            await beforeCommitHook(conn, tx);

        await tx.CommitAsync(ct);
        return dto with { Name = name, UpdatedAtUtc = now };
    }

    public async Task<AdminJobsPageDto> ListJobsAsync(string? status, string? source, int limit, int offset, CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var boundedLimit = Math.Clamp(limit, 1, 200);
        var boundedOffset = Math.Max(0, offset);

        var items = (await conn.QueryAsync<AdminJobDto>(new CommandDefinition(
            """
            SELECT id, source, kind, status, retry_count AS RetryCount, discovered, processed, failed,
                   error_message AS ErrorMessage, requested_at AS RequestedAtUtc, completed_at AS CompletedAtUtc
            FROM knowledge.ingestion_jobs
            WHERE (@Status IS NULL OR status = @Status)
              AND (@Source IS NULL OR source = @Source)
            ORDER BY requested_at DESC
            LIMIT @Limit OFFSET @Offset;
            """,
            new { Status = string.IsNullOrWhiteSpace(status) ? null : status, Source = string.IsNullOrWhiteSpace(source) ? null : source, Limit = boundedLimit, Offset = boundedOffset },
            cancellationToken: ct))).ToArray();

        var total = await conn.ExecuteScalarAsync<int>(new CommandDefinition(
            """
            SELECT COUNT(*) FROM knowledge.ingestion_jobs
            WHERE (@Status IS NULL OR status = @Status)
              AND (@Source IS NULL OR source = @Source);
            """,
            new { Status = string.IsNullOrWhiteSpace(status) ? null : status, Source = string.IsNullOrWhiteSpace(source) ? null : source },
            cancellationToken: ct));

        return new AdminJobsPageDto(items, total);
    }

    public async Task<(AdminJobDto? Job, int StatusCode, string? Error)> RetryJobAsync(Guid id, string actorPrincipal, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var existing = await conn.QuerySingleOrDefaultAsync<AdminJobDto>(new CommandDefinition(
            """
            SELECT id, source, kind, status, retry_count AS RetryCount, discovered, processed, failed,
                   error_message AS ErrorMessage, requested_at AS RequestedAtUtc, completed_at AS CompletedAtUtc
            FROM knowledge.ingestion_jobs
            WHERE id = @Id
            FOR UPDATE;
            """,
            new { Id = id },
            tx,
            cancellationToken: ct));

        if (existing is null)
            return (null, 404, $"Ingestion job '{id}' was not found.");

        if (existing.Status is not ("Failed" or "DeadLettered"))
            return (null, 409, $"Cannot retry job in status '{existing.Status}'.");

        var updated = await conn.QuerySingleAsync<AdminJobDto>(new CommandDefinition(
            """
            UPDATE knowledge.ingestion_jobs
            SET status = 'Queued',
                claimed_by = NULL,
                lease_token = NULL,
                completed_at = NULL,
                heartbeat_at = NULL,
                error_message = NULL,
                version = version + 1
            WHERE id = @Id
            RETURNING id, source, kind, status, retry_count AS RetryCount, discovered, processed, failed,
                      error_message AS ErrorMessage, requested_at AS RequestedAtUtc, completed_at AS CompletedAtUtc;
            """,
            new { Id = id },
            tx,
            cancellationToken: ct));

        await EnqueueAuditOutboxAsync(conn, tx, actorPrincipal, "AdminJobRetried", $"job:{id:D}", existing.RetryCount, now, ct);
        await tx.CommitAsync(ct);
        wakeupSignal.Signal();
        return (updated, 200, null);
    }

    public async Task<IReadOnlyList<AdminFormatDto>> ListFormatsAsync(CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = (await conn.QueryAsync<FormatRow>(new CommandDefinition(
            "SELECT name, extensions, mime_types AS MimeTypes, enabled, max_bytes AS MaxBytes, parser_name AS ParserName FROM hemou_meta.admin_formats ORDER BY name;",
            cancellationToken: ct))).ToList();

        if (rows.Count > 0)
            return rows.Select(r => new AdminFormatDto(r.Name, r.Extensions, r.MimeTypes, r.Enabled, r.MaxBytes, r.ParserName)).ToArray();

        return formatOptions.Value.Rules
            .Select(f => new AdminFormatDto(f.Name, f.Extensions, f.MimeTypes, f.Enabled, f.MaxBytes, f.ParserName))
            .ToArray();
    }

    public async Task<AdminFormatDto> UpsertFormatAsync(string name, AdminFormatDto dto, string actorPrincipal, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO hemou_meta.admin_formats (name, extensions, mime_types, enabled, max_bytes, parser_name, updated_at)
            VALUES (@Name, @Extensions, @MimeTypes, @Enabled, @MaxBytes, @ParserName, @Now)
            ON CONFLICT (name) DO UPDATE SET
                extensions = EXCLUDED.extensions,
                mime_types = EXCLUDED.mime_types,
                enabled = EXCLUDED.enabled,
                max_bytes = EXCLUDED.max_bytes,
                parser_name = EXCLUDED.parser_name,
                updated_at = EXCLUDED.updated_at;
            """,
            new { Name = name, Extensions = dto.Extensions.ToArray(), MimeTypes = dto.MimeTypes.ToArray(), dto.Enabled, dto.MaxBytes, dto.ParserName, Now = now },
            tx,
            cancellationToken: ct));

        await EnqueueAuditOutboxAsync(conn, tx, actorPrincipal, "AdminFormatUpserted", $"format:{name}", dto.Extensions.Count, now, ct);
        await tx.CommitAsync(ct);
        return dto with { Name = name };
    }

    public async Task<IReadOnlyList<AdminDocumentTypeDto>> ListDocumentTypesAsync(CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = (await conn.QueryAsync<DocTypeRow>(new CommandDefinition(
            "SELECT name, description, classifier_rules::text AS ClassifierRulesJson, fields::text AS FieldsJson FROM hemou_meta.admin_document_types ORDER BY name;",
            cancellationToken: ct))).ToList();

        if (rows.Count > 0)
        {
            return rows.Select(r => new AdminDocumentTypeDto(
                r.Name,
                r.Description,
                JsonSerializer.Deserialize<AdminClassifierRuleDto[]>(r.ClassifierRulesJson, JsonOptions) ?? [],
                JsonSerializer.Deserialize<AdminFieldSchemaDto[]>(r.FieldsJson, JsonOptions) ?? [])).ToArray();
        }

        return docTypeRegistry.GetAllTypes()
            .Select(d => new AdminDocumentTypeDto(
                d.Name,
                d.DisplayLabel,
                d.ClassifierRules.Select(r => new AdminClassifierRuleDto(r.Pattern, r.Weight)).ToArray(),
                d.FieldSchemas.Select(f => new AdminFieldSchemaDto(f.Name, f.DataType.ToString(), f.Required, f.ValidatorKey, f.IsPersonalData)).ToArray()))
            .ToArray();
    }

    public async Task<AdminDocumentTypeDto> UpsertDocumentTypeAsync(string name, AdminDocumentTypeDto dto, string actorPrincipal, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO hemou_meta.admin_document_types (name, description, classifier_rules, fields, updated_at)
            VALUES (@Name, @Description, CAST(@RulesJson AS jsonb), CAST(@FieldsJson AS jsonb), @Now)
            ON CONFLICT (name) DO UPDATE SET
                description = EXCLUDED.description,
                classifier_rules = EXCLUDED.classifier_rules,
                fields = EXCLUDED.fields,
                updated_at = EXCLUDED.updated_at;
            """,
            new
            {
                Name = name,
                dto.Description,
                RulesJson = JsonSerializer.Serialize(dto.ClassifierRules, JsonOptions),
                FieldsJson = JsonSerializer.Serialize(dto.Fields, JsonOptions),
                Now = now
            },
            tx,
            cancellationToken: ct));

        await EnqueueAuditOutboxAsync(conn, tx, actorPrincipal, "AdminDocumentTypeUpserted", $"document-type:{name}", dto.Fields.Count, now, ct);
        await tx.CommitAsync(ct);
        return dto with { Name = name };
    }

    public async Task<IReadOnlyList<AdminTemplateDto>> ListTemplatesAsync(CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = (await conn.QueryAsync<TemplateRow>(new CommandDefinition(
            "SELECT id, document_type AS DocumentType, signature_rules::text AS SignatureRulesJson, zones::text AS ZonesJson FROM hemou_meta.admin_templates ORDER BY id;",
            cancellationToken: ct))).ToList();

        if (rows.Count > 0)
        {
            return rows.Select(r => new AdminTemplateDto(
                r.Id,
                r.DocumentType,
                JsonSerializer.Deserialize<string[]>(r.SignatureRulesJson, JsonOptions) ?? [],
                JsonSerializer.Deserialize<AdminTemplateZoneDto[]>(r.ZonesJson, JsonOptions) ?? [])).ToArray();
        }

        return docTypeRegistry.GetTemplatesForType("Drawing")
            .Select(t => new AdminTemplateDto(
                t.Id,
                "Drawing",
                t.SignatureRules.ToArray(),
                t.Zones.Select(z => new AdminTemplateZoneDto(z.FieldName, z.NormalizedLeft, z.NormalizedBottom, z.NormalizedRight, z.NormalizedTop)).ToArray()))
            .ToArray();
    }

    public async Task<AdminTemplateDto> UpsertTemplateAsync(string id, AdminTemplateDto dto, string actorPrincipal, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO hemou_meta.admin_templates (id, document_type, signature_rules, zones, updated_at)
            VALUES (@Id, @DocumentType, CAST(@SigJson AS jsonb), CAST(@ZonesJson AS jsonb), @Now)
            ON CONFLICT (id) DO UPDATE SET
                document_type = EXCLUDED.document_type,
                signature_rules = EXCLUDED.signature_rules,
                zones = EXCLUDED.zones,
                updated_at = EXCLUDED.updated_at;
            """,
            new
            {
                Id = id,
                dto.DocumentType,
                SigJson = JsonSerializer.Serialize(dto.SignatureRules, JsonOptions),
                ZonesJson = JsonSerializer.Serialize(dto.Zones, JsonOptions),
                Now = now
            },
            tx,
            cancellationToken: ct));

        await EnqueueAuditOutboxAsync(conn, tx, actorPrincipal, "AdminTemplateUpserted", $"template:{id}", dto.Zones.Count, now, ct);
        await tx.CommitAsync(ct);
        return dto with { Id = id };
    }

    public async Task<IReadOnlyList<AdminIndexProfileDto>> ListIndexProfilesAsync(CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = (await conn.QueryAsync<AdminIndexProfileDto>(new CommandDefinition(
            """
            SELECT name, embedding_model AS EmbeddingModel, embedding_dimensions AS EmbeddingDimensions,
                   full_text_config AS FullTextConfig, target_tokens AS TargetTokens,
                   max_tokens AS MaxTokens, overlap_tokens AS OverlapTokens
            FROM hemou_meta.admin_index_profiles ORDER BY name;
            """,
            cancellationToken: ct))).ToList();

        if (rows.Count > 0)
            return rows;

        return indexProfileOptions.Value
            .Select(kv => new AdminIndexProfileDto(kv.Key, kv.Value.EmbeddingModel, kv.Value.EmbeddingDimensions, kv.Value.FullTextConfig, kv.Value.Chunking.TargetTokens, kv.Value.Chunking.MaxTokens, kv.Value.Chunking.OverlapTokens))
            .ToArray();
    }

    public async Task<AdminIndexProfileDto> UpsertIndexProfileAsync(string name, AdminIndexProfileDto dto, string actorPrincipal, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO hemou_meta.admin_index_profiles (name, embedding_model, embedding_dimensions, full_text_config, target_tokens, max_tokens, overlap_tokens, updated_at)
            VALUES (@Name, @EmbeddingModel, @EmbeddingDimensions, @FullTextConfig, @TargetTokens, @MaxTokens, @OverlapTokens, @Now)
            ON CONFLICT (name) DO UPDATE SET
                embedding_model = EXCLUDED.embedding_model,
                embedding_dimensions = EXCLUDED.embedding_dimensions,
                full_text_config = EXCLUDED.full_text_config,
                target_tokens = EXCLUDED.target_tokens,
                max_tokens = EXCLUDED.max_tokens,
                overlap_tokens = EXCLUDED.overlap_tokens,
                updated_at = EXCLUDED.updated_at;
            """,
            new { Name = name, dto.EmbeddingModel, dto.EmbeddingDimensions, dto.FullTextConfig, dto.TargetTokens, dto.MaxTokens, dto.OverlapTokens, Now = now },
            tx,
            cancellationToken: ct));

        await EnqueueAuditOutboxAsync(conn, tx, actorPrincipal, "AdminIndexProfileUpserted", $"index-profile:{name}", dto.EmbeddingDimensions, now, ct);
        await tx.CommitAsync(ct);
        return dto with { Name = name };
    }

    public async Task<IReadOnlyList<AdminAiProviderDto>> ListAiProvidersAsync(CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = (await conn.QueryAsync<AiProviderRow>(new CommandDefinition(
            "SELECT id, role, provider, endpoint, model, deployment_name AS DeploymentName, secret_ref AS SecretRef, is_active AS IsActive FROM hemou_meta.admin_ai_providers ORDER BY id;",
            cancellationToken: ct))).ToList();

        if (rows.Count > 0)
        {
            return rows.Select(r => new AdminAiProviderDto(
                r.Id, r.Role, r.Provider, r.Endpoint, r.Model, r.DeploymentName, r.SecretRef, HasSecretConfigured(r.SecretRef), r.IsActive)).ToArray();
        }

        var ai = aiOptions.Value;
        return
        [
            new AdminAiProviderDto(
                "default-chat",
                "Chat",
                ai.ChatProvider,
                ai.Endpoint,
                ai.ChatModel,
                ai.DeploymentName,
                null,
                !string.IsNullOrWhiteSpace(ai.ApiKey),
                true),
            new AdminAiProviderDto(
                "default-embedding",
                "Embedding",
                ai.Provider,
                ai.Endpoint,
                ai.EmbeddingModel,
                ai.DeploymentName,
                null,
                !string.IsNullOrWhiteSpace(ai.ApiKey),
                true)
        ];
    }

    public async Task<AdminAiProviderDto> UpsertAiProviderAsync(string id, AdminAiProviderUpsertRequest req, string actorPrincipal, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO hemou_meta.admin_ai_providers (id, role, provider, endpoint, model, deployment_name, secret_ref, is_active, updated_at)
            VALUES (@Id, @Role, @Provider, @Endpoint, @Model, @DeploymentName, @SecretRef, @IsActive, @Now)
            ON CONFLICT (id) DO UPDATE SET
                role = EXCLUDED.role,
                provider = EXCLUDED.provider,
                endpoint = EXCLUDED.endpoint,
                model = EXCLUDED.model,
                deployment_name = EXCLUDED.deployment_name,
                secret_ref = EXCLUDED.secret_ref,
                is_active = EXCLUDED.is_active,
                updated_at = EXCLUDED.updated_at;
            """,
            new { Id = id, req.Role, req.Provider, req.Endpoint, req.Model, req.DeploymentName, req.SecretRef, req.IsActive, Now = now },
            tx,
            cancellationToken: ct));

        await EnqueueAuditOutboxAsync(conn, tx, actorPrincipal, "AdminAiProviderUpserted", $"ai-provider:{id}", req.IsActive ? 1 : 0, now, ct);
        await tx.CommitAsync(ct);

        return new AdminAiProviderDto(
            id, req.Role, req.Provider, req.Endpoint, req.Model, req.DeploymentName, req.SecretRef, HasSecretConfigured(req.SecretRef), req.IsActive);
    }

    public async Task<AdminSettingsDto> GetSettingsAsync(CancellationToken ct)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<SettingsRow>(new CommandDefinition(
            """
            SELECT ocr_enabled AS OcrEnabled, ocr_languages AS OcrLanguages, max_upload_bytes AS MaxUploadBytes,
                   worker_timeout_seconds AS WorkerTimeoutSeconds, worker_memory_mb AS WorkerMemoryMb,
                   retrieval_cache_enabled AS RetrievalCacheEnabled, retrieval_cache_ttl_seconds AS RetrievalCacheTtlSeconds
            FROM hemou_meta.admin_settings WHERE id = 1;
            """,
            cancellationToken: ct));

        if (row is not null)
        {
            return new AdminSettingsDto(
                row.OcrEnabled, row.OcrLanguages, row.MaxUploadBytes, row.WorkerTimeoutSeconds,
                row.WorkerMemoryMb, row.RetrievalCacheEnabled, row.RetrievalCacheTtlSeconds);
        }

        return new AdminSettingsDto(
            ocrOptions.Value.Enabled,
            ocrOptions.Value.Languages,
            ingestionOptions.Value.MaxUploadBytes,
            parsingOptions.Value.WorkerTimeoutSeconds,
            parsingOptions.Value.WorkerMemoryMb,
            cachingOptions.Value.RetrievalCacheEnabled,
            cachingOptions.Value.RetrievalCacheTtlSeconds);
    }

    public async Task<AdminSettingsDto> UpdateSettingsAsync(AdminSettingsDto dto, string actorPrincipal, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO hemou_meta.admin_settings (id, ocr_enabled, ocr_languages, max_upload_bytes, worker_timeout_seconds, worker_memory_mb, retrieval_cache_enabled, retrieval_cache_ttl_seconds, updated_at)
            VALUES (1, @OcrEnabled, @OcrLanguages, @MaxUploadBytes, @WorkerTimeoutSeconds, @WorkerMemoryMb, @RetrievalCacheEnabled, @RetrievalCacheTtlSeconds, @Now)
            ON CONFLICT (id) DO UPDATE SET
                ocr_enabled = EXCLUDED.ocr_enabled,
                ocr_languages = EXCLUDED.ocr_languages,
                max_upload_bytes = EXCLUDED.max_upload_bytes,
                worker_timeout_seconds = EXCLUDED.worker_timeout_seconds,
                worker_memory_mb = EXCLUDED.worker_memory_mb,
                retrieval_cache_enabled = EXCLUDED.retrieval_cache_enabled,
                retrieval_cache_ttl_seconds = EXCLUDED.retrieval_cache_ttl_seconds,
                updated_at = EXCLUDED.updated_at;
            """,
            new
            {
                dto.OcrEnabled,
                OcrLanguages = dto.OcrLanguages.ToArray(),
                dto.MaxUploadBytes,
                dto.WorkerTimeoutSeconds,
                dto.WorkerMemoryMb,
                dto.RetrievalCacheEnabled,
                dto.RetrievalCacheTtlSeconds,
                Now = now
            },
            tx,
            cancellationToken: ct));

        await EnqueueAuditOutboxAsync(conn, tx, actorPrincipal, "AdminSettingsUpdated", "settings:global", dto.WorkerTimeoutSeconds, now, ct);
        await tx.CommitAsync(ct);
        return dto;
    }

    private bool HasSecretConfigured(string? secretRef)
    {
        if (string.IsNullOrWhiteSpace(secretRef))
            return false;

        return !string.IsNullOrWhiteSpace(configuration[secretRef]) ||
               !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(secretRef));
    }

    private static async Task EnqueueAuditOutboxAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string actorPrincipal,
        string actionType,
        string resourceId,
        int principalCount,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var evt = new AdminChangeAuditedV1(
            Guid.NewGuid(),
            now,
            Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
            actorPrincipal,
            actionType,
            resourceId,
            true,
            principalCount);

        var payloadJson = JsonSerializer.Serialize(evt, evt.GetType());

        const string sql = """
            INSERT INTO hemou_meta.outbox_messages (
                event_id,
                occurred_at,
                event_type,
                schema_version,
                payload_json,
                correlation_id
            ) VALUES (
                @EventId,
                @OccurredAtUtc,
                @EventType,
                @SchemaVersion,
                CAST(@PayloadJson AS jsonb),
                @CorrelationId
            )
            ON CONFLICT (event_id) DO NOTHING;
            """;

        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                evt.EventId,
                evt.OccurredAtUtc,
                evt.EventType,
                evt.SchemaVersion,
                PayloadJson = payloadJson,
                evt.CorrelationId
            },
            tx,
            cancellationToken: ct));
    }

    private sealed record SourceRow(string Name, string Kind, string RootPath, string IndexProfile, string[] AllowedPrincipals, bool Enabled, DateTimeOffset UpdatedAt);
    private sealed record FormatRow(string Name, string[] Extensions, string[] MimeTypes, bool Enabled, long? MaxBytes, string? ParserName);
    private sealed record DocTypeRow(string Name, string Description, string ClassifierRulesJson, string FieldsJson);
    private sealed record TemplateRow(string Id, string DocumentType, string SignatureRulesJson, string ZonesJson);
    private sealed record AiProviderRow(string Id, string Role, string Provider, string Endpoint, string Model, string? DeploymentName, string? SecretRef, bool IsActive);
    private sealed record SettingsRow(bool OcrEnabled, string[] OcrLanguages, long MaxUploadBytes, int WorkerTimeoutSeconds, int WorkerMemoryMb, bool RetrievalCacheEnabled, int RetrievalCacheTtlSeconds);
}

using System.Text.Json;
using Dapper;
using Hemou.Application.Admin;
using Hemou.Application.Security;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Hemou.Infrastructure.Admin;

public sealed class AdminConfigurationRepository(
    IDbSession dbSession,
    IConfiguration configuration,
    ISecretResolver? secretResolver = null) : IAdminConfigurationRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<(AdminSourceDto Dto, bool Changed)> UpsertSourceAsync(
        string name,
        AdminSourceDto dto,
        CancellationToken ct = default)
    {
        var (conn, tx) = RequireSession();
        var now = DateTimeOffset.UtcNow;
        var principals = dto.AllowedPrincipals.ToArray();

        var existing = await conn.QuerySingleOrDefaultAsync<AdminSourceRepoRow>(new CommandDefinition(
            """
            SELECT kind, root_path AS RootPath, index_profile AS IndexProfile,
                   allowed_principals AS AllowedPrincipals, enabled,
                   allow_external_ai_egress AS AllowExternalAiEgress,
                   data_classification AS DataClassification,
                   pii_redaction_before_external AS PiiRedactionBeforeExternal
            FROM hemou_meta.admin_sources WHERE name = @Name;
            """,
            new { Name = name },
            tx,
            cancellationToken: ct));

        var classificationText = dto.DataClassification.ToString();
        var changed = existing is null ||
                      !string.Equals(existing.Kind, dto.Kind, StringComparison.Ordinal) ||
                      !string.Equals(existing.RootPath, dto.RootPath, StringComparison.Ordinal) ||
                      !string.Equals(existing.IndexProfile, dto.IndexProfile, StringComparison.Ordinal) ||
                      existing.Enabled != dto.Enabled ||
                      existing.AllowExternalAiEgress != dto.AllowExternalAiEgress ||
                      !string.Equals(existing.DataClassification, classificationText, StringComparison.Ordinal) ||
                      existing.PiiRedactionBeforeExternal != dto.PiiRedactionBeforeExternal ||
                      !existing.AllowedPrincipals.SequenceEqual(principals, StringComparer.Ordinal);

        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO hemou_meta.admin_sources (
                name, kind, root_path, index_profile, allowed_principals, enabled,
                allow_external_ai_egress, data_classification, pii_redaction_before_external, updated_at)
            VALUES (
                @Name, @Kind, @RootPath, @IndexProfile, @AllowedPrincipals, @Enabled,
                @AllowExternalAiEgress, @DataClassification, @PiiRedactionBeforeExternal, @Now)
            ON CONFLICT (name) DO UPDATE SET
                kind = EXCLUDED.kind,
                root_path = EXCLUDED.root_path,
                index_profile = EXCLUDED.index_profile,
                allowed_principals = EXCLUDED.allowed_principals,
                enabled = EXCLUDED.enabled,
                allow_external_ai_egress = EXCLUDED.allow_external_ai_egress,
                data_classification = EXCLUDED.data_classification,
                pii_redaction_before_external = EXCLUDED.pii_redaction_before_external,
                updated_at = EXCLUDED.updated_at;
            """,
            new
            {
                Name = name,
                dto.Kind,
                dto.RootPath,
                dto.IndexProfile,
                AllowedPrincipals = principals,
                dto.Enabled,
                dto.AllowExternalAiEgress,
                DataClassification = classificationText,
                dto.PiiRedactionBeforeExternal,
                Now = now
            },
            tx,
            cancellationToken: ct));

        return (dto with { Name = name, UpdatedAtUtc = now }, changed);
    }

    public async Task<(AdminJobDto? Job, int StatusCode, string? Error)> RetryJobAsync(Guid id, CancellationToken ct = default)
    {
        var (conn, tx) = RequireSession();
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

        return (updated, 200, null);
    }

    public async Task<(AdminFormatDto Dto, bool Changed)> UpsertFormatAsync(
        string name,
        AdminFormatDto dto,
        CancellationToken ct = default)
    {
        var (conn, tx) = RequireSession();
        var now = DateTimeOffset.UtcNow;
        var exts = dto.Extensions.ToArray();
        var mimes = dto.MimeTypes.ToArray();

        var existing = await conn.QuerySingleOrDefaultAsync<AdminFormatRepoRow>(new CommandDefinition(
            "SELECT extensions, mime_types AS MimeTypes, enabled, max_bytes AS MaxBytes, parser_name AS ParserName FROM hemou_meta.admin_formats WHERE name = @Name;",
            new { Name = name },
            tx,
            cancellationToken: ct));

        var changed = existing is null ||
                      existing.Enabled != dto.Enabled ||
                      existing.MaxBytes != dto.MaxBytes ||
                      !string.Equals(existing.ParserName, dto.ParserName, StringComparison.Ordinal) ||
                      !existing.Extensions.SequenceEqual(exts, StringComparer.Ordinal) ||
                      !existing.MimeTypes.SequenceEqual(mimes, StringComparer.Ordinal);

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
            new { Name = name, Extensions = exts, MimeTypes = mimes, dto.Enabled, dto.MaxBytes, dto.ParserName, Now = now },
            tx,
            cancellationToken: ct));

        return (dto with { Name = name }, changed);
    }

    public async Task<(AdminDocumentTypeDto Dto, bool Changed)> UpsertDocumentTypeAsync(
        string name,
        AdminDocumentTypeDto dto,
        CancellationToken ct = default)
    {
        var (conn, tx) = RequireSession();
        var now = DateTimeOffset.UtcNow;
        var rulesJson = JsonSerializer.Serialize(dto.ClassifierRules, JsonOptions);
        var fieldsJson = JsonSerializer.Serialize(dto.Fields, JsonOptions);

        var existing = await conn.QuerySingleOrDefaultAsync<AdminDocTypeRepoRow>(new CommandDefinition(
            "SELECT description, classifier_rules::text AS RulesJson, fields::text AS FieldsJson FROM hemou_meta.admin_document_types WHERE name = @Name;",
            new { Name = name },
            tx,
            cancellationToken: ct));

        var changed = existing is null ||
                      !string.Equals(existing.Description, dto.Description, StringComparison.Ordinal) ||
                      !string.Equals(existing.RulesJson, rulesJson, StringComparison.Ordinal) ||
                      !string.Equals(existing.FieldsJson, fieldsJson, StringComparison.Ordinal);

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
            new { Name = name, dto.Description, RulesJson = rulesJson, FieldsJson = fieldsJson, Now = now },
            tx,
            cancellationToken: ct));

        return (dto with { Name = name }, changed);
    }

    public async Task<(AdminTemplateDto Dto, bool Changed)> UpsertTemplateAsync(
        string id,
        AdminTemplateDto dto,
        CancellationToken ct = default)
    {
        var (conn, tx) = RequireSession();
        var now = DateTimeOffset.UtcNow;
        var sigJson = JsonSerializer.Serialize(dto.SignatureRules, JsonOptions);
        var zonesJson = JsonSerializer.Serialize(dto.Zones, JsonOptions);

        var existing = await conn.QuerySingleOrDefaultAsync<AdminTemplateRepoRow>(new CommandDefinition(
            "SELECT document_type AS DocumentType, signature_rules::text AS SigJson, zones::text AS ZonesJson FROM hemou_meta.admin_templates WHERE id = @Id;",
            new { Id = id },
            tx,
            cancellationToken: ct));

        var changed = existing is null ||
                      !string.Equals(existing.DocumentType, dto.DocumentType, StringComparison.Ordinal) ||
                      !string.Equals(existing.SigJson, sigJson, StringComparison.Ordinal) ||
                      !string.Equals(existing.ZonesJson, zonesJson, StringComparison.Ordinal);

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
            new { Id = id, dto.DocumentType, SigJson = sigJson, ZonesJson = zonesJson, Now = now },
            tx,
            cancellationToken: ct));

        return (dto with { Id = id }, changed);
    }

    public async Task<(AdminIndexProfileDto Dto, bool Changed)> UpsertIndexProfileAsync(
        string name,
        AdminIndexProfileDto dto,
        CancellationToken ct = default)
    {
        var (conn, tx) = RequireSession();
        var now = DateTimeOffset.UtcNow;

        var existing = await conn.QuerySingleOrDefaultAsync<AdminIndexProfileDto>(new CommandDefinition(
            """
            SELECT name, embedding_model AS EmbeddingModel, embedding_dimensions AS EmbeddingDimensions,
                   full_text_config AS FullTextConfig, target_tokens AS TargetTokens,
                   max_tokens AS MaxTokens, overlap_tokens AS OverlapTokens,
                   embedding_provider_id AS EmbeddingProviderId,
                   extraction_provider_id AS ExtractionProviderId,
                   ocr_provider_id AS OcrProviderId
            FROM hemou_meta.admin_index_profiles WHERE name = @Name;
            """,
            new { Name = name },
            tx,
            cancellationToken: ct));

        var changed = existing is null || existing != (dto with { Name = name });

        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO hemou_meta.admin_index_profiles (
                name, embedding_model, embedding_dimensions, full_text_config, target_tokens, max_tokens, overlap_tokens,
                embedding_provider_id, extraction_provider_id, ocr_provider_id, updated_at)
            VALUES (
                @Name, @EmbeddingModel, @EmbeddingDimensions, @FullTextConfig, @TargetTokens, @MaxTokens, @OverlapTokens,
                @EmbeddingProviderId, @ExtractionProviderId, @OcrProviderId, @Now)
            ON CONFLICT (name) DO UPDATE SET
                embedding_model = EXCLUDED.embedding_model,
                embedding_dimensions = EXCLUDED.embedding_dimensions,
                full_text_config = EXCLUDED.full_text_config,
                target_tokens = EXCLUDED.target_tokens,
                max_tokens = EXCLUDED.max_tokens,
                overlap_tokens = EXCLUDED.overlap_tokens,
                embedding_provider_id = EXCLUDED.embedding_provider_id,
                extraction_provider_id = EXCLUDED.extraction_provider_id,
                ocr_provider_id = EXCLUDED.ocr_provider_id,
                updated_at = EXCLUDED.updated_at;
            """,
            new
            {
                Name = name,
                dto.EmbeddingModel,
                dto.EmbeddingDimensions,
                dto.FullTextConfig,
                dto.TargetTokens,
                dto.MaxTokens,
                dto.OverlapTokens,
                dto.EmbeddingProviderId,
                dto.ExtractionProviderId,
                dto.OcrProviderId,
                Now = now
            },
            tx,
            cancellationToken: ct));

        return (dto with { Name = name }, changed);
    }

    public async Task<(AdminAiProviderDto Dto, bool Changed)> UpsertAiProviderAsync(
        string id,
        AdminAiProviderUpsertRequest req,
        CancellationToken ct = default)
    {
        var (conn, tx) = RequireSession();
        var now = DateTimeOffset.UtcNow;

        var existing = await conn.QuerySingleOrDefaultAsync<AdminAiProviderRepoRow>(new CommandDefinition(
            """
            SELECT role, provider, endpoint, model, deployment_name AS DeploymentName,
                   secret_ref AS SecretRef, is_active AS IsActive,
                   supports_embeddings AS SupportsEmbeddings,
                   supports_extraction AS SupportsExtraction,
                   supports_ocr AS SupportsOcr,
                   auth_scheme AS AuthScheme,
                   auth_header_name AS AuthHeaderName,
                   is_external AS IsExternal,
                   embedding_dimensions AS EmbeddingDimensions,
                   max_requests_per_minute AS MaxRequestsPerMinute,
                   max_tokens_per_day AS MaxTokensPerDay
            FROM hemou_meta.admin_ai_providers WHERE id = @Id;
            """,
            new { Id = id },
            tx,
            cancellationToken: ct));

        var changed = existing is null ||
                      !string.Equals(existing.Role, req.Role, StringComparison.Ordinal) ||
                      !string.Equals(existing.Provider, req.Provider, StringComparison.Ordinal) ||
                      !string.Equals(existing.Endpoint, req.Endpoint, StringComparison.Ordinal) ||
                      !string.Equals(existing.Model, req.Model, StringComparison.Ordinal) ||
                      !string.Equals(existing.DeploymentName, req.DeploymentName, StringComparison.Ordinal) ||
                      !string.Equals(existing.SecretRef, req.SecretRef, StringComparison.Ordinal) ||
                      existing.IsActive != req.IsActive ||
                      existing.SupportsEmbeddings != req.SupportsEmbeddings ||
                      existing.SupportsExtraction != req.SupportsExtraction ||
                      existing.SupportsOcr != req.SupportsOcr ||
                      !string.Equals(existing.AuthScheme, req.AuthScheme, StringComparison.Ordinal) ||
                      !string.Equals(existing.AuthHeaderName, req.AuthHeaderName, StringComparison.Ordinal) ||
                      existing.IsExternal != req.IsExternal ||
                      existing.EmbeddingDimensions != req.EmbeddingDimensions ||
                      existing.MaxRequestsPerMinute != req.MaxRequestsPerMinute ||
                      existing.MaxTokensPerDay != req.MaxTokensPerDay;

        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO hemou_meta.admin_ai_providers (
                id, role, provider, endpoint, model, deployment_name, secret_ref, is_active,
                supports_embeddings, supports_extraction, supports_ocr,
                auth_scheme, auth_header_name, is_external, embedding_dimensions,
                max_requests_per_minute, max_tokens_per_day, updated_at)
            VALUES (
                @Id, @Role, @Provider, @Endpoint, @Model, @DeploymentName, @SecretRef, @IsActive,
                @SupportsEmbeddings, @SupportsExtraction, @SupportsOcr,
                @AuthScheme, @AuthHeaderName, @IsExternal, @EmbeddingDimensions,
                @MaxRequestsPerMinute, @MaxTokensPerDay, @Now)
            ON CONFLICT (id) DO UPDATE SET
                role = EXCLUDED.role,
                provider = EXCLUDED.provider,
                endpoint = EXCLUDED.endpoint,
                model = EXCLUDED.model,
                deployment_name = EXCLUDED.deployment_name,
                secret_ref = EXCLUDED.secret_ref,
                is_active = EXCLUDED.is_active,
                supports_embeddings = EXCLUDED.supports_embeddings,
                supports_extraction = EXCLUDED.supports_extraction,
                supports_ocr = EXCLUDED.supports_ocr,
                auth_scheme = EXCLUDED.auth_scheme,
                auth_header_name = EXCLUDED.auth_header_name,
                is_external = EXCLUDED.is_external,
                embedding_dimensions = EXCLUDED.embedding_dimensions,
                max_requests_per_minute = EXCLUDED.max_requests_per_minute,
                max_tokens_per_day = EXCLUDED.max_tokens_per_day,
                updated_at = EXCLUDED.updated_at;
            """,
            new
            {
                Id = id,
                req.Role,
                req.Provider,
                req.Endpoint,
                req.Model,
                req.DeploymentName,
                req.SecretRef,
                req.IsActive,
                req.SupportsEmbeddings,
                req.SupportsExtraction,
                req.SupportsOcr,
                req.AuthScheme,
                req.AuthHeaderName,
                req.IsExternal,
                req.EmbeddingDimensions,
                req.MaxRequestsPerMinute,
                req.MaxTokensPerDay,
                Now = now
            },
            tx,
            cancellationToken: ct));

        var hasSecret = !string.IsNullOrWhiteSpace(req.SecretRef) &&
                        (secretResolver is not null
                            ? secretResolver.IsConfigured(req.SecretRef)
                            : (!string.IsNullOrWhiteSpace(configuration[req.SecretRef]) ||
                               !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(req.SecretRef))));

        return (new AdminAiProviderDto(
            id, req.Role, req.Provider, req.Endpoint, req.Model, req.DeploymentName, req.SecretRef, hasSecret, req.IsActive,
            req.SupportsEmbeddings, req.SupportsExtraction, req.SupportsOcr, req.AuthScheme, req.AuthHeaderName,
            req.IsExternal, req.EmbeddingDimensions, req.MaxRequestsPerMinute, req.MaxTokensPerDay), changed);
    }

    public async Task<(AdminSettingsDto Dto, bool Changed)> UpdateSettingsAsync(AdminSettingsDto dto, CancellationToken ct = default)
    {
        var (conn, tx) = RequireSession();
        var now = DateTimeOffset.UtcNow;
        var langs = dto.OcrLanguages.ToArray();

        var existing = await conn.QuerySingleOrDefaultAsync<AdminSettingsRepoRow>(new CommandDefinition(
            """
            SELECT ocr_enabled AS OcrEnabled, ocr_languages AS OcrLanguages, max_upload_bytes AS MaxUploadBytes,
                   worker_timeout_seconds AS WorkerTimeoutSeconds, worker_memory_mb AS WorkerMemoryMb,
                   retrieval_cache_enabled AS RetrievalCacheEnabled, retrieval_cache_ttl_seconds AS RetrievalCacheTtlSeconds
            FROM hemou_meta.admin_settings WHERE id = 1;
            """,
            transaction: tx,
            cancellationToken: ct));

        var changed = existing is null ||
                      existing.OcrEnabled != dto.OcrEnabled ||
                      !existing.OcrLanguages.SequenceEqual(langs, StringComparer.Ordinal) ||
                      existing.MaxUploadBytes != dto.MaxUploadBytes ||
                      existing.WorkerTimeoutSeconds != dto.WorkerTimeoutSeconds ||
                      existing.WorkerMemoryMb != dto.WorkerMemoryMb ||
                      existing.RetrievalCacheEnabled != dto.RetrievalCacheEnabled ||
                      existing.RetrievalCacheTtlSeconds != dto.RetrievalCacheTtlSeconds;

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
                OcrLanguages = langs,
                dto.MaxUploadBytes,
                dto.WorkerTimeoutSeconds,
                dto.WorkerMemoryMb,
                dto.RetrievalCacheEnabled,
                dto.RetrievalCacheTtlSeconds,
                Now = now
            },
            tx,
            cancellationToken: ct));

        return (dto, changed);
    }

    private (NpgsqlConnection Connection, NpgsqlTransaction Transaction) RequireSession()
    {
        var conn = dbSession.Connection
            ?? throw new InvalidOperationException("Admin repository requires an active unit of work connection.");
        var tx = dbSession.Transaction
            ?? throw new InvalidOperationException("Admin repository requires an active unit of work transaction.");
        return (conn, tx);
    }
}

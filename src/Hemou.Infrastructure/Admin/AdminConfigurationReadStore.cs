using System.Text.Json;
using Dapper;
using Hemou.Application.Admin;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Intelligence;
using Hemou.Application.Security;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Caching;
using Hemou.Infrastructure.Deployment;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Hemou.Infrastructure.Knowledge.Ocr;
using Hemou.Infrastructure.Knowledge.Parsing;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.Admin;

public sealed class AdminConfigurationReadStore(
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
    ISecretResolver? secretResolver = null,
    IOptions<RuntimeOptions>? runtimeOptions = null) : IAdminConfigurationReadStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<AdminSourceDto>> ListSourcesAsync(CancellationToken ct = default)
    {
        var merged = sourceRegistry.List()
            .ToDictionary(
                s => s.Name,
                s => new AdminSourceDto(s.Name, s.Kind.ToString(), s.RootPath, s.IndexProfile, s.AllowedPrincipals.ToArray(), true, DateTimeOffset.UtcNow),
                StringComparer.OrdinalIgnoreCase);

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<AdminSourceReadRow>(new CommandDefinition(
            """
            SELECT name, kind, root_path AS RootPath, index_profile AS IndexProfile,
                   allowed_principals AS AllowedPrincipals, enabled, updated_at AS UpdatedAt,
                   allow_external_ai_egress AS AllowExternalAiEgress,
                   data_classification AS DataClassification,
                   pii_redaction_before_external AS PiiRedactionBeforeExternal
            FROM hemou_meta.admin_sources;
            """,
            cancellationToken: ct));

        foreach (var r in rows)
        {
            var classification = Enum.TryParse<DataClassification>(r.DataClassification, ignoreCase: true, out var parsed)
                ? parsed
                : DataClassification.Internal;

            merged[r.Name] = new AdminSourceDto(
                r.Name, r.Kind, r.RootPath, r.IndexProfile, r.AllowedPrincipals, r.Enabled, r.UpdatedAt,
                r.AllowExternalAiEgress, classification, r.PiiRedactionBeforeExternal);
        }

        return merged.Values.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<AdminJobsPageDto> ListJobsAsync(string? status, string? source, int limit, int offset, CancellationToken ct = default)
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

    public async Task<IReadOnlyList<AdminFormatDto>> ListFormatsAsync(CancellationToken ct = default)
    {
        var merged = formatOptions.Value.Rules
            .ToDictionary(
                f => f.Name,
                f => new AdminFormatDto(f.Name, f.Extensions, f.MimeTypes, f.Enabled, f.MaxBytes, f.ParserName),
                StringComparer.OrdinalIgnoreCase);

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<AdminFormatReadRow>(new CommandDefinition(
            "SELECT name, extensions, mime_types AS MimeTypes, enabled, max_bytes AS MaxBytes, parser_name AS ParserName FROM hemou_meta.admin_formats;",
            cancellationToken: ct));

        foreach (var r in rows)
            merged[r.Name] = new AdminFormatDto(r.Name, r.Extensions, r.MimeTypes, r.Enabled, r.MaxBytes, r.ParserName);

        return merged.Values.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<IReadOnlyList<AdminDocumentTypeDto>> ListDocumentTypesAsync(CancellationToken ct = default)
    {
        var merged = docTypeRegistry.GetAllTypes()
            .ToDictionary(
                d => d.Name,
                d => new AdminDocumentTypeDto(
                    d.Name,
                    d.DisplayLabel,
                    d.ClassifierRules.Select(r => new AdminClassifierRuleDto(r.Pattern, r.Weight)).ToArray(),
                    d.FieldSchemas.Select(f => new AdminFieldSchemaDto(
                        f.Name,
                        f.DataType.ToString(),
                        f.Required,
                        f.ValidationRegex,
                        f.IsPersonalData,
                        f.NormalizerKey,
                        f.ValidatorKey)).ToArray()),
                StringComparer.OrdinalIgnoreCase);

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<AdminDocTypeReadRow>(new CommandDefinition(
            "SELECT name, description, classifier_rules::text AS ClassifierRulesJson, fields::text AS FieldsJson FROM hemou_meta.admin_document_types;",
            cancellationToken: ct));

        foreach (var r in rows)
        {
            merged[r.Name] = new AdminDocumentTypeDto(
                r.Name,
                r.Description,
                JsonSerializer.Deserialize<AdminClassifierRuleDto[]>(r.ClassifierRulesJson, JsonOptions) ?? [],
                JsonSerializer.Deserialize<AdminFieldSchemaDto[]>(r.FieldsJson, JsonOptions) ?? []);
        }

        return merged.Values.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<IReadOnlyList<AdminTemplateDto>> ListTemplatesAsync(CancellationToken ct = default)
    {
        var merged = docTypeRegistry.GetTemplatesForType("Drawing")
            .ToDictionary(
                t => t.Id,
                t => new AdminTemplateDto(
                    t.Id,
                    "Drawing",
                    t.SignatureRules.ToArray(),
                    t.Zones.Select(z => new AdminTemplateZoneDto(z.FieldName, z.NormalizedLeft, z.NormalizedBottom, z.NormalizedRight, z.NormalizedTop)).ToArray()),
                StringComparer.OrdinalIgnoreCase);

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<AdminTemplateReadRow>(new CommandDefinition(
            "SELECT id, document_type AS DocumentType, signature_rules::text AS SignatureRulesJson, zones::text AS ZonesJson FROM hemou_meta.admin_templates;",
            cancellationToken: ct));

        foreach (var r in rows)
        {
            merged[r.Id] = new AdminTemplateDto(
                r.Id,
                r.DocumentType,
                JsonSerializer.Deserialize<string[]>(r.SignatureRulesJson, JsonOptions) ?? [],
                JsonSerializer.Deserialize<AdminTemplateZoneDto[]>(r.ZonesJson, JsonOptions) ?? []);
        }

        return merged.Values.OrderBy(t => t.Id, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<IReadOnlyList<AdminIndexProfileDto>> ListIndexProfilesAsync(CancellationToken ct = default)
    {
        var merged = indexProfileOptions.Value
            .ToDictionary(
                kv => kv.Key,
                kv => new AdminIndexProfileDto(kv.Key, kv.Value.EmbeddingModel, kv.Value.EmbeddingDimensions, kv.Value.FullTextConfig, kv.Value.Chunking.TargetTokens, kv.Value.Chunking.MaxTokens, kv.Value.Chunking.OverlapTokens),
                StringComparer.OrdinalIgnoreCase);

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<AdminIndexProfileDto>(new CommandDefinition(
            """
            SELECT name, embedding_model AS EmbeddingModel, embedding_dimensions AS EmbeddingDimensions,
                   full_text_config AS FullTextConfig, target_tokens AS TargetTokens,
                   max_tokens AS MaxTokens, overlap_tokens AS OverlapTokens,
                   embedding_provider_id AS EmbeddingProviderId,
                   extraction_provider_id AS ExtractionProviderId,
                   ocr_provider_id AS OcrProviderId
            FROM hemou_meta.admin_index_profiles;
            """,
            cancellationToken: ct));

        foreach (var r in rows)
            merged[r.Name] = r;

        return merged.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<IReadOnlyList<AdminAiProviderDto>> ListAiProvidersAsync(CancellationToken ct = default)
    {
        var ai = aiOptions.Value;
        var merged = new Dictionary<string, AdminAiProviderDto>(StringComparer.OrdinalIgnoreCase)
        {
            ["default-chat"] = new(
                "default-chat", "Chat", ai.ChatProvider, ai.Endpoint, ai.ChatModel, ai.DeploymentName, null,
                !string.IsNullOrWhiteSpace(ai.ApiKey), true,
                SupportsExtraction: true,
                IsExternal: ai.ChatProvider is "OpenAI" or "AzureOpenAI"),
            ["default-embedding"] = new(
                "default-embedding", "Embedding", ai.Provider, ai.Endpoint, ai.EmbeddingModel, ai.DeploymentName, null,
                !string.IsNullOrWhiteSpace(ai.ApiKey), true,
                SupportsEmbeddings: true,
                IsExternal: ai.Provider is "OpenAI" or "AzureOpenAI",
                EmbeddingDimensions: ai.EmbeddingDimensions > 0 ? ai.EmbeddingDimensions : null)
        };

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<AdminAiProviderReadRow>(new CommandDefinition(
            """
            SELECT id, role, provider, endpoint, model, deployment_name AS DeploymentName,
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
            FROM hemou_meta.admin_ai_providers;
            """,
            cancellationToken: ct));

        foreach (var r in rows)
        {
            merged[r.Id] = new AdminAiProviderDto(
                r.Id, r.Role, r.Provider, r.Endpoint, r.Model, r.DeploymentName, r.SecretRef,
                HasSecretConfigured(r.SecretRef), r.IsActive,
                r.SupportsEmbeddings, r.SupportsExtraction, r.SupportsOcr,
                r.AuthScheme, r.AuthHeaderName, r.IsExternal,
                r.EmbeddingDimensions, r.MaxRequestsPerMinute, r.MaxTokensPerDay);
        }

        return merged.Values.OrderBy(p => p.Id, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public async Task<AdminSettingsDto> GetSettingsAsync(CancellationToken ct = default)
    {
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<AdminSettingsReadRow>(new CommandDefinition(
            """
            SELECT ocr_enabled AS OcrEnabled, ocr_languages AS OcrLanguages, max_upload_bytes AS MaxUploadBytes,
                   worker_timeout_seconds AS WorkerTimeoutSeconds, worker_memory_mb AS WorkerMemoryMb,
                   retrieval_cache_enabled AS RetrievalCacheEnabled, retrieval_cache_ttl_seconds AS RetrievalCacheTtlSeconds
            FROM hemou_meta.admin_settings WHERE id = 1;
            """,
            cancellationToken: ct));

        var allowRetrievalCache = (runtimeOptions?.Value.Role ?? RuntimeRole.All) == RuntimeRole.All;

        if (row is not null)
        {
            return new AdminSettingsDto(
                row.OcrEnabled, row.OcrLanguages, row.MaxUploadBytes, row.WorkerTimeoutSeconds,
                row.WorkerMemoryMb, allowRetrievalCache && row.RetrievalCacheEnabled, row.RetrievalCacheTtlSeconds);
        }

        return new AdminSettingsDto(
            ocrOptions.Value.Enabled,
            ocrOptions.Value.Languages,
            ingestionOptions.Value.MaxUploadBytes,
            parsingOptions.Value.WorkerTimeoutSeconds,
            parsingOptions.Value.WorkerMemoryMb,
            allowRetrievalCache && cachingOptions.Value.RetrievalCacheEnabled,
            cachingOptions.Value.RetrievalCacheTtlSeconds);
    }

    private bool HasSecretConfigured(string? secretRef)
    {
        if (string.IsNullOrWhiteSpace(secretRef))
            return false;

        if (secretResolver is not null)
            return secretResolver.IsConfigured(secretRef);

        return !string.IsNullOrWhiteSpace(configuration[secretRef]) ||
               !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(secretRef));
    }
}

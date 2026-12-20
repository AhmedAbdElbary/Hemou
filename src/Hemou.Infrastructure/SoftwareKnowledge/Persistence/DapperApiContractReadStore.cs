using System.Text.Json;
using Dapper;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class DapperApiContractReadStore(IDbConnectionFactory connectionFactory)
    : IApiContractReadStore
{
    private const string ContractColumns = """
        c.id AS Id,
        c.repository_id AS RepositoryId,
        c.source_name AS SourceName,
        c.relative_path AS RelativePath,
        c.contract_kind AS ContractKind,
        c.spec_version AS SpecVersion,
        c.title AS Title,
        c.version AS Version,
        c.commit_sha AS CommitSha,
        c.file_hash AS FileHash,
        c.dependency_fingerprint AS DependencyFingerprint,
        c.security_schemes_json::text AS SecuritySchemesJson,
        c.updated_at AS UpdatedAtUtc
        """;

    public async Task<ApiContractPageDto> ListAsync(
        ListApiContractsQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.CallerPrincipals.Count == 0)
            return new ApiContractPageDto([], 0, query.Page, query.PageSize);

        const string filter = """
            WHERE c.allowed_principals && @CallerPrincipals
              AND (@Kind::text IS NULL OR lower(c.contract_kind) = lower(@Kind::text))
              AND (@RepositoryId::uuid IS NULL OR c.repository_id = @RepositoryId::uuid)
              AND (@Path::text IS NULL OR strpos(lower(c.relative_path), lower(@Path::text)) > 0)
            """;

        var sql = $"""
            SELECT count(*)::int
            FROM software_knowledge.api_contracts c
            {filter};

            SELECT
                {ContractColumns},
                (SELECT count(*)::int
                 FROM software_knowledge.api_operations o
                 WHERE o.api_contract_id = c.id
                   AND o.allowed_principals && @CallerPrincipals) AS OperationCount
            FROM software_knowledge.api_contracts c
            {filter}
            ORDER BY c.relative_path ASC, c.id ASC
            LIMIT @PageSize OFFSET @Offset;
            """;

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var grid = await conn.QueryMultipleAsync(new CommandDefinition(
            sql,
            new
            {
                CallerPrincipals = query.CallerPrincipals.ToArray(),
                query.Kind,
                query.RepositoryId,
                query.Path,
                query.PageSize,
                Offset = (long)(query.Page - 1) * query.PageSize
            },
            cancellationToken: cancellationToken));

        var totalCount = await grid.ReadSingleAsync<int>();
        var rows = await grid.ReadAsync<ApiContractRow>();

        var items = rows
            .Select(r => new ApiContractSummaryDto(
                r.Id,
                r.RepositoryId,
                r.SourceName,
                r.RelativePath,
                r.ContractKind,
                r.SpecVersion,
                r.Title,
                r.Version,
                r.CommitSha,
                r.OperationCount,
                r.UpdatedAtUtc))
            .ToArray();

        return new ApiContractPageDto(items, totalCount, query.Page, query.PageSize);
    }

    public async Task<ApiContractDetailDto?> GetAsync(
        GetApiContractQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (query.CallerPrincipals.Count == 0)
            return null;

        var sql = $"""
            SELECT
                {ContractColumns}
            FROM software_knowledge.api_contracts c
            WHERE c.id = @Id
              AND c.allowed_principals && @CallerPrincipals;

            SELECT
                o.id AS Id,
                o.identifier AS Identifier,
                o.operation_kind AS OperationKind,
                o.method_or_direction AS MethodOrDirection,
                o.path_or_topic AS PathOrTopic,
                o.summary AS Summary,
                o.request_schema_json::text AS RequestSchemaJson,
                o.response_schema_json::text AS ResponseSchemaJson,
                o.effective_auth_requirements_json::text AS EffectiveAuthJson
            FROM software_knowledge.api_operations o
            JOIN software_knowledge.api_contracts c ON c.id = o.api_contract_id
            WHERE o.api_contract_id = @Id
              AND c.allowed_principals && @CallerPrincipals
              AND o.allowed_principals && @CallerPrincipals
            ORDER BY o.operation_kind ASC, o.identifier ASC;
            """;

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var grid = await conn.QueryMultipleAsync(new CommandDefinition(
            sql,
            new { query.Id, CallerPrincipals = query.CallerPrincipals.ToArray() },
            cancellationToken: cancellationToken));

        var contract = await grid.ReadSingleOrDefaultAsync<ApiContractRow>();
        if (contract is null)
            return null;

        var operations = (await grid.ReadAsync<ApiOperationRow>())
            .Select(o => new ApiOperationDto(
                o.Id,
                o.Identifier,
                o.OperationKind,
                o.MethodOrDirection,
                o.PathOrTopic,
                o.Summary,
                ParseOptionalJson(o.RequestSchemaJson),
                ParseOptionalJson(o.ResponseSchemaJson),
                ParseJson(o.EffectiveAuthJson)))
            .ToArray();

        return new ApiContractDetailDto(
            contract.Id,
            contract.RepositoryId,
            contract.SourceName,
            contract.RelativePath,
            contract.ContractKind,
            contract.SpecVersion,
            contract.Title,
            contract.Version,
            contract.CommitSha,
            contract.FileHash,
            contract.DependencyFingerprint,
            contract.UpdatedAtUtc,
            ParseJson(contract.SecuritySchemesJson),
            operations);
    }

    private static JsonElement ParseJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static JsonElement? ParseOptionalJson(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : ParseJson(json);
}
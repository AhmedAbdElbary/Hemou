using System.Text.Json;

namespace Hemou.Api.Endpoints;

internal sealed record ApiContractDetailApiResponse(
    Guid Id,
    Guid? RepositoryId,
    string SourceName,
    string RelativePath,
    string ContractKind,
    string SpecVersion,
    string? Title,
    string? Version,
    string? CommitSha,
    string FileHash,
    string DependencyFingerprint,
    DateTimeOffset UpdatedAtUtc,
    JsonElement SecuritySchemes,
    IReadOnlyList<ApiOperationApiResponse> Operations);
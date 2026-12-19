using System.Text.Json;

namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record ApiContractDetailDto(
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
    IReadOnlyList<ApiOperationDto> Operations);
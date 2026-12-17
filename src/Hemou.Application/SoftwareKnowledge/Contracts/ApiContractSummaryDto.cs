namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record ApiContractSummaryDto(
    Guid Id,
    Guid? RepositoryId,
    string SourceName,
    string RelativePath,
    string ContractKind,
    string SpecVersion,
    string? Title,
    string? Version,
    string? CommitSha,
    int OperationCount,
    DateTimeOffset UpdatedAtUtc);
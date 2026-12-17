namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

internal sealed class ApiContractRow
{
    public Guid Id { get; init; }
    public Guid? RepositoryId { get; init; }
    public string SourceName { get; init; } = string.Empty;
    public string RelativePath { get; init; } = string.Empty;
    public string ContractKind { get; init; } = string.Empty;
    public string SpecVersion { get; init; } = string.Empty;
    public string? Title { get; init; }
    public string? Version { get; init; }
    public string? CommitSha { get; init; }
    public string FileHash { get; init; } = string.Empty;
    public string DependencyFingerprint { get; init; } = string.Empty;
    public string SecuritySchemesJson { get; init; } = "[]";
    public int OperationCount { get; init; }
    public DateTimeOffset UpdatedAtUtc { get; init; }
}
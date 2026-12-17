namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class ApiContractEntity
{
    public Guid Id { get; set; }
    public Guid? RepositoryId { get; set; }
    public string SourceName { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public string ContractKind { get; set; } = string.Empty;
    public string SpecVersion { get; set; } = string.Empty;
    public string? Title { get; set; }
    public string? Version { get; set; }
    public string? CommitSha { get; set; }
    public string FileHash { get; set; } = string.Empty;
    public string DependencyFingerprint { get; set; } = string.Empty;
    public string SecuritySchemesJson { get; set; } = "[]";
    public string[] AllowedPrincipals { get; set; } = [];
    public long AclVersion { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public List<ApiOperationEntity> Operations { get; set; } = [];
}
using Hemou.SharedKernel;

namespace Hemou.Domain.SoftwareKnowledge;

/// <summary>
/// An API contract file (OpenAPI, AsyncAPI or protobuf) discovered in a code repository.
/// The ACL is strictly inherited from the parent repository and only moves forward by <see cref="AclVersion"/>.
/// The definition is only replaced with a successfully parsed one, so a malformed revision never wipes
/// the last valid contract.
/// </summary>
public sealed class ApiContract : AggregateRoot<ApiContractId>
{
    private readonly List<SecuritySchemeDefinition> _securitySchemes = [];
    private readonly List<ApiOperationDescriptor> _operations = [];

    private ApiContract(
        ApiContractId id,
        RepoId? repositoryId,
        string sourceName,
        RelativePath relativePath,
        CommitSha? commitSha,
        string fileHash,
        DependencyFingerprint dependencyFingerprint,
        ApiContractDefinition definition,
        AccessControlList accessControlList,
        long aclVersion,
        DateTimeOffset updatedAtUtc)
        : base(id)
    {
        RepositoryId = repositoryId;
        SourceName = sourceName;
        RelativePath = relativePath;
        CommitSha = commitSha;
        FileHash = fileHash;
        DependencyFingerprint = dependencyFingerprint;
        Kind = definition.Kind;
        Version = definition.Version;
        Title = definition.Title;
        _securitySchemes.AddRange(definition.SecuritySchemes);
        _operations.AddRange(definition.Operations);
        AccessControlList = accessControlList;
        AclVersion = aclVersion;
        UpdatedAtUtc = updatedAtUtc;
    }

    public RepoId? RepositoryId { get; }
    public string SourceName { get; }
    public RelativePath RelativePath { get; }
    public CommitSha? CommitSha { get; private set; }
    public string FileHash { get; private set; }
    public DependencyFingerprint DependencyFingerprint { get; private set; }
    public ContractKind Kind { get; private set; }
    public ContractVersion Version { get; private set; }
    public string? Title { get; private set; }
    public IReadOnlyList<SecuritySchemeDefinition> SecuritySchemes => _securitySchemes.AsReadOnly();
    public IReadOnlyList<ApiOperationDescriptor> Operations => _operations.AsReadOnly();
    public AccessControlList AccessControlList { get; private set; }
    public long AclVersion { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static ApiContract Create(
        ApiContractId id,
        RepoId? repositoryId,
        string sourceName,
        RelativePath relativePath,
        CommitSha? commitSha,
        string fileHash,
        DependencyFingerprint dependencyFingerprint,
        ApiContractDefinition definition,
        AccessControlList repositoryAcl,
        long repositoryAclVersion,
        DateTimeOffset utcNow)
    {
        var contract = Rehydrate(
            id,
            repositoryId,
            sourceName,
            relativePath,
            commitSha,
            fileHash,
            dependencyFingerprint,
            definition,
            repositoryAcl,
            repositoryAclVersion,
            utcNow);

        contract.RaiseDomainEvent(new ApiContractIndexed(
            contract.Id.Value,
            contract.RepositoryId?.Value,
            contract.RelativePath.Value,
            contract.DependencyFingerprint.Value,
            utcNow));

        return contract;
    }

    public static ApiContract Rehydrate(
        ApiContractId id,
        RepoId? repositoryId,
        string sourceName,
        RelativePath relativePath,
        CommitSha? commitSha,
        string fileHash,
        DependencyFingerprint dependencyFingerprint,
        ApiContractDefinition definition,
        AccessControlList accessControlList,
        long aclVersion,
        DateTimeOffset updatedAtUtc)
    {
        if (string.IsNullOrWhiteSpace(sourceName))
            throw new ArgumentException("Source name cannot be empty.", nameof(sourceName));

        ArgumentNullException.ThrowIfNull(relativePath);
        ArgumentNullException.ThrowIfNull(dependencyFingerprint);
        ArgumentNullException.ThrowIfNull(accessControlList);
        if (aclVersion < 1)
            throw new ArgumentOutOfRangeException(nameof(aclVersion), aclVersion, "AclVersion must be >= 1.");

        ValidateFileHash(fileHash);
        ValidateDefinition(definition);

        return new ApiContract(
            id,
            repositoryId,
            sourceName.Trim(),
            relativePath,
            commitSha,
            fileHash.Trim().ToLowerInvariant(),
            dependencyFingerprint,
            definition,
            accessControlList,
            aclVersion,
            updatedAtUtc);
    }

    public bool RequiresReindex(string fileHash, DependencyFingerprint dependencyFingerprint)
    {
        ArgumentNullException.ThrowIfNull(dependencyFingerprint);
        return !string.Equals(FileHash, fileHash?.Trim().ToLowerInvariant(), StringComparison.Ordinal)
               || DependencyFingerprint != dependencyFingerprint;
    }

    /// <summary>Replaces the parsed definition. Validation happens before any state change.</summary>
    public void ReplaceDefinition(
        CommitSha? commitSha,
        string fileHash,
        DependencyFingerprint dependencyFingerprint,
        ApiContractDefinition definition,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(dependencyFingerprint);
        ValidateFileHash(fileHash);
        ValidateDefinition(definition);

        CommitSha = commitSha;
        FileHash = fileHash.Trim().ToLowerInvariant();
        DependencyFingerprint = dependencyFingerprint;
        Kind = definition.Kind;
        Version = definition.Version;
        Title = definition.Title;
        _securitySchemes.Clear();
        _securitySchemes.AddRange(definition.SecuritySchemes);
        _operations.Clear();
        _operations.AddRange(definition.Operations);
        UpdatedAtUtc = utcNow;

        RaiseDomainEvent(new ApiContractIndexed(
            Id.Value,
            RepositoryId?.Value,
            RelativePath.Value,
            DependencyFingerprint.Value,
            utcNow));
    }

    /// <summary>
    /// Inherits the parent repository ACL. Returns <c>false</c> (no change) when the supplied version is
    /// older than or equal to the current one, so ACL versions only move forward.
    /// </summary>
    public bool ApplyRepositoryAcl(AccessControlList repositoryAcl, long repositoryAclVersion, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(repositoryAcl);
        if (repositoryAclVersion <= AclVersion)
            return false;

        AccessControlList = repositoryAcl;
        AclVersion = repositoryAclVersion;
        UpdatedAtUtc = utcNow;
        return true;
    }

    public void MarkRemoved(DateTimeOffset utcNow)
    {
        RaiseDomainEvent(new ApiContractRemoved(
            Id.Value,
            RepositoryId?.Value,
            RelativePath.Value,
            utcNow));
    }

    private static void ValidateFileHash(string fileHash)
    {
        if (string.IsNullOrWhiteSpace(fileHash) || fileHash.Trim().Length != 64)
            throw new ArgumentException("FileHash must be a 64-character SHA-256 hex string.", nameof(fileHash));
    }

    private static void ValidateDefinition(ApiContractDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(definition.Version);
        ArgumentNullException.ThrowIfNull(definition.SecuritySchemes);
        ArgumentNullException.ThrowIfNull(definition.Operations);

        var duplicate = definition.Operations
            .GroupBy(o => o.Identifier, StringComparer.Ordinal)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
            throw new ArgumentException(
                $"Operation identifier '{duplicate.Key}' is not unique within the contract.",
                nameof(definition));
    }
}

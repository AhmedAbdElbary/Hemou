using Hemou.SharedKernel;

namespace Hemou.Domain.SoftwareKnowledge;

public sealed class Repository : AggregateRoot<RepoId>
{
    private Repository(
        RepoId id,
        string name,
        RemoteUrl remoteUrl,
        BranchName branch,
        CommitSha? lastSyncedCommitSha,
        AclFingerprint aclFingerprint,
        AccessControlList accessControlList,
        long aclVersion,
        DateTimeOffset updatedAtUtc)
        : base(id)
    {
        Name = name;
        RemoteUrl = remoteUrl;
        Branch = branch;
        LastSyncedCommitSha = lastSyncedCommitSha;
        AclFingerprint = aclFingerprint;
        AccessControlList = accessControlList;
        AclVersion = aclVersion;
        UpdatedAtUtc = updatedAtUtc;
    }

    public string Name { get; private set; }
    public RemoteUrl RemoteUrl { get; private set; }
    public BranchName Branch { get; private set; }
    public CommitSha? LastSyncedCommitSha { get; private set; }
    public AclFingerprint AclFingerprint { get; private set; }
    public AccessControlList AccessControlList { get; private set; }
    public long AclVersion { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static Repository Create(
        RepoId id,
        string name,
        RemoteUrl remoteUrl,
        BranchName branch,
        AccessControlList accessControlList,
        DateTimeOffset utcNow)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Repository name cannot be empty.", nameof(name));

        ArgumentNullException.ThrowIfNull(remoteUrl);
        ArgumentNullException.ThrowIfNull(branch);
        ArgumentNullException.ThrowIfNull(accessControlList);

        var fingerprint = AclFingerprint.FromAcl(accessControlList);
        return new Repository(
            id,
            name.Trim(),
            remoteUrl,
            branch,
            lastSyncedCommitSha: null,
            fingerprint,
            accessControlList,
            aclVersion: 1,
            utcNow);
    }

    public static Repository Rehydrate(
        RepoId id,
        string name,
        RemoteUrl remoteUrl,
        BranchName branch,
        CommitSha? lastSyncedCommitSha,
        AclFingerprint aclFingerprint,
        AccessControlList accessControlList,
        long aclVersion,
        DateTimeOffset updatedAtUtc)
    {
        if (aclVersion < 1)
            throw new ArgumentOutOfRangeException(nameof(aclVersion), "ACL version must be at least 1.");

        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Repository name cannot be empty.", nameof(name));

        ArgumentNullException.ThrowIfNull(remoteUrl);
        ArgumentNullException.ThrowIfNull(branch);
        ArgumentNullException.ThrowIfNull(aclFingerprint);
        ArgumentNullException.ThrowIfNull(accessControlList);

        return new Repository(
            id,
            name.Trim(),
            remoteUrl,
            branch,
            lastSyncedCommitSha,
            aclFingerprint,
            accessControlList,
            aclVersion,
            updatedAtUtc);
    }

    public RepositorySyncChange RecordSync(
        CommitSha commitSha,
        AccessControlList accessControlList,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(commitSha);
        ArgumentNullException.ThrowIfNull(accessControlList);

        var newFingerprint = AclFingerprint.FromAcl(accessControlList);
        var commitChanged = LastSyncedCommitSha != commitSha;
        var aclChanged = AclFingerprint != newFingerprint;

        if (!commitChanged && !aclChanged)
            return RepositorySyncChange.None;

        AccessControlList = accessControlList;
        AclFingerprint = newFingerprint;
        UpdatedAtUtc = utcNow;
        if (aclChanged)
            AclVersion++;

        if (!commitChanged)
        {
            RaiseDomainEvent(new RepositoryAclChanged(
                Id.Value,
                Name,
                newFingerprint.Value,
                accessControlList.AllowedPrincipals.Select(p => p.ToString()).OrderBy(s => s, StringComparer.Ordinal).ToArray(),
                utcNow));
            return RepositorySyncChange.AclOnly;
        }

        LastSyncedCommitSha = commitSha;
        RaiseDomainEvent(new RepositorySynced(Id.Value, Name, commitSha.Value, utcNow));

        if (aclChanged)
        {
            RaiseDomainEvent(new RepositoryAclChanged(
                Id.Value,
                Name,
                newFingerprint.Value,
                accessControlList.AllowedPrincipals.Select(p => p.ToString()).OrderBy(s => s, StringComparer.Ordinal).ToArray(),
                utcNow));
        }

        return RepositorySyncChange.CommitSynced;
    }

    public bool UpdateAcl(AccessControlList accessControlList, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(accessControlList);

        var newFingerprint = AclFingerprint.FromAcl(accessControlList);
        if (AclFingerprint == newFingerprint)
            return false;

        AccessControlList = accessControlList;
        AclFingerprint = newFingerprint;
        UpdatedAtUtc = utcNow;
        AclVersion++;

        RaiseDomainEvent(new RepositoryAclChanged(
            Id.Value,
            Name,
            newFingerprint.Value,
            accessControlList.AllowedPrincipals.Select(p => p.ToString()).OrderBy(s => s, StringComparer.Ordinal).ToArray(),
            utcNow));

        return true;
    }

    public void UpdateRemoteAndBranch(RemoteUrl remoteUrl, BranchName branch, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(remoteUrl);
        ArgumentNullException.ThrowIfNull(branch);

        RemoteUrl = remoteUrl;
        Branch = branch;
        UpdatedAtUtc = utcNow;
    }
}

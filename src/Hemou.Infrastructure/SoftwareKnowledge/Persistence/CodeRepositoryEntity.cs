namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

public sealed class CodeRepositoryEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string RemoteUrl { get; set; } = string.Empty;
    public string Branch { get; set; } = string.Empty;
    public string? LastSyncedCommitSha { get; set; }
    public string AclHash { get; set; } = string.Empty;
    public string[] AllowedPrincipals { get; set; } = [];
    public long AclVersion { get; set; } = 1;
    public DateTimeOffset UpdatedAt { get; set; }
}

namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

internal sealed class CodeRepositoryRow
{
    public Guid Id { get; init; }
    public string Name { get; init; } = string.Empty;
    public string RemoteUrl { get; init; } = string.Empty;
    public string Branch { get; init; } = string.Empty;
    public string? LastSyncedCommitSha { get; init; }
    public string[] AllowedPrincipals { get; init; } = [];
    public DateTimeOffset UpdatedAtUtc { get; init; }
}

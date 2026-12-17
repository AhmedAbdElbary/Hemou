namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record CodeRepositoryDto(
    Guid Id,
    string Name,
    string RemoteUrl,
    string Branch,
    string? LastSyncedCommitSha,
    IReadOnlyList<string> AllowedPrincipals,
    DateTimeOffset UpdatedAtUtc);

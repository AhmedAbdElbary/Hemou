namespace Hemou.Api.Endpoints;

internal sealed record CodeRepositoryApiResponse(
    Guid Id,
    string Name,
    string RemoteUrl,
    string Branch,
    string? LastSyncedCommitSha,
    DateTimeOffset UpdatedAtUtc);

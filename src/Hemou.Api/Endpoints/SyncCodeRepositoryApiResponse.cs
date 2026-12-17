namespace Hemou.Api.Endpoints;

internal sealed record SyncCodeRepositoryApiResponse(
    string RepositoryName,
    string CommitSha,
    string Mode,
    int FilesProcessed,
    int FilesRemoved);

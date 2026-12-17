namespace Hemou.MockInternalApi;

public sealed record StoredWriteResult(
    int StatusCode,
    string ResponseJson,
    string? ETag);

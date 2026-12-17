namespace Hemou.MockInternalApi;

internal sealed record IdempotencyEntry(
    string Operation,
    string PayloadHash,
    int StatusCode,
    string ResponseJson,
    string? ETag);

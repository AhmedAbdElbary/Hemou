namespace Hemou.MockInternalApi;

public sealed record VersionedRecord<T>(T Record, string ETag);

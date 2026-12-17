namespace Hemou.Application.Admin;

public sealed record AdminSettingsDto(
    bool OcrEnabled,
    IReadOnlyList<string> OcrLanguages,
    long MaxUploadBytes,
    int WorkerTimeoutSeconds,
    int WorkerMemoryMb,
    bool RetrievalCacheEnabled,
    int RetrievalCacheTtlSeconds);

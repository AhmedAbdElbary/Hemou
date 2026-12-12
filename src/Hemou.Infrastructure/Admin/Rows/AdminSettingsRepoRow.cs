namespace Hemou.Infrastructure.Admin;

internal sealed class AdminSettingsRepoRow
{
    public bool OcrEnabled { get; set; }
    public string[] OcrLanguages { get; set; } = [];
    public long MaxUploadBytes { get; set; }
    public int WorkerTimeoutSeconds { get; set; }
    public int WorkerMemoryMb { get; set; }
    public bool RetrievalCacheEnabled { get; set; }
    public int RetrievalCacheTtlSeconds { get; set; }
}

using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class IngestionOptions
{
    public const string SectionName = "Hemou:Ingestion";

    public bool EnableWorker { get; init; } = true;

    [Range(1, 3600)]
    public int WorkerPollIntervalSeconds { get; init; } = 5;

    [Range(1, 32)]
    public int MaxConcurrency { get; init; } = 1;

    [Range(5, 86_400)]
    public int StaleJobTimeoutSeconds { get; init; } = 300;

    [Range(1, 3600)]
    public int LeaseRenewalIntervalSeconds { get; init; } = 60;

    [Range(1, 512)]
    public int EmbeddingBatchSize { get; init; } = 16;

    [Range(1, 20)]
    public int MaxJobRetries { get; init; } = 3;

    [Range(1, 524_288_000)]
    public long MaxUploadBytes { get; init; } = 52_428_800;

    public string[] UploadDefaultPrincipals { get; init; } = [];

    public IngestionSourceOptions[] Sources { get; init; } = [];
}

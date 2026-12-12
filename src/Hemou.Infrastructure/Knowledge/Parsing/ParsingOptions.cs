using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Knowledge.Parsing;

public sealed class ParsingOptions
{
    public const string SectionName = "Hemou:Parsing";

    [Range(2, 100)]
    public int HeaderFooterMinPages { get; init; } = 3;

    [Range(0.1, 1.0)]
    public double HeaderFooterRepeatThreshold { get; init; } = 0.6;

    [Range(1, 1_000_000)]
    public int MaxTableRows { get; init; } = 5_000;

    [Range(1, 10_000_000)]
    public int MaxSpreadsheetCells { get; init; } = 100_000;

    [Range(1, 1_000)]
    public int MaxEmailAttachments { get; init; } = 50;

    [Range(1024, 2_147_483_648)]
    public long MaxExpandedOfficeBytes { get; init; } = 104_857_600;

    [Range(0.1, 64.0)]
    public double WorkerCpuLimit { get; init; } = 1.0;

    [Range(64, 16_384)]
    public int WorkerMemoryMb { get; init; } = 512;

    [Range(1, 3600)]
    public int WorkerTimeoutSeconds { get; init; } = 60;

    [Range(16, 16_384)]
    public int TempStorageQuotaMb { get; init; } = 256;

    public string? WorkerExecutablePath { get; init; }
}

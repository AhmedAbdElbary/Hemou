using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Outbox;

public sealed class OutboxOptions
{
    public const string SectionName = "Hemou:Outbox";

    [Range(50, 60000)]
    public int PollIntervalMs { get; set; } = 500;

    [Range(1, 500)]
    public int BatchSize { get; set; } = 50;

    [Range(5, 3600)]
    public int ClaimLeaseSeconds { get; set; } = 30;

    [Range(1, 50)]
    public int MaxRetryAttempts { get; set; } = 5;
}

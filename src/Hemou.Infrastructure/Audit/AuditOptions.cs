using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Audit;

public sealed class AuditOptions
{
    public const string SectionName = "Hemou:Audit";

    [Range(1, 36500)]
    public int RetentionDays { get; set; } = 365;

    [Range(1, 36500)]
    public int PayloadRetentionDays { get; set; } = 90;

    public bool EnablePiiRedaction { get; set; } = true;

    public List<string> PiiPatterns { get; set; } = [];

    [Range(5, 86400)]
    public int RetentionPollIntervalSeconds { get; set; } = 3600;
}

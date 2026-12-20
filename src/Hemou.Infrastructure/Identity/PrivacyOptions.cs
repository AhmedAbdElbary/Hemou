using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Identity;

public sealed class PrivacyOptions
{
    public const string SectionName = "Hemou:Privacy";

    [Range(1, 8760)]
    public int DsrExportMaxAgeHours { get; set; } = 24;

    [Range(1, 36500)]
    public int DsrRecordRetentionDays { get; set; } = 365;

    [Required(AllowEmptyStrings = false)]
    public string AuditTombstoneReasonCode { get; set; } = "gdpr-erasure";
}

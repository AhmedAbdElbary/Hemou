namespace Hemou.Application.Identity.Contracts;

public sealed record PrivacySettingsDto(
    int DsrExportMaxAgeHours,
    int DsrRecordRetentionDays,
    string AuditTombstoneReasonCode);

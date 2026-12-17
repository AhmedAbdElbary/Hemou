namespace Hemou.Domain.Audit;

public sealed record AuditVerificationEntry(
    AuditEntry Entry,
    string? SurvivingPayloadJson);

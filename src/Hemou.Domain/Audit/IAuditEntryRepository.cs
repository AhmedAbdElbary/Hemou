namespace Hemou.Domain.Audit;

public interface IAuditEntryRepository
{
    Task<AuditEntry> GetHeadAsync(CancellationToken cancellationToken = default);
    Task AppendAsync(
        AuditEntry entry,
        string redactedPayloadJson,
        DateTimeOffset payloadExpiresAtUtc,
        CancellationToken cancellationToken = default);
}

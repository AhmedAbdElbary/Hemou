namespace Hemou.Domain.Audit;

public enum AuditChainStatus
{
    Valid = 0,
    ValidPayloadExpired = 1,
    Broken = 2
}

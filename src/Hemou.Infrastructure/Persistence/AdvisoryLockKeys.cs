namespace Hemou.Infrastructure.Persistence;

/// <summary>
/// Reserved PostgreSQL advisory lock keys in the range 600002000-600002099
/// (disjoint from AuditOutboxConsumer.ChainAdvisoryLockKey = 600001001L).
/// </summary>
public static class AdvisoryLockKeys
{
    public const long DbMigrations = 600002001L;
}

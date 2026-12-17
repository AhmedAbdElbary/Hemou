namespace Hemou.Infrastructure.Persistence;

public sealed record DatabasePreflightResult(
    int PgMajorVersion,
    bool PgVectorAvailable,
    bool SslInUse,
    bool IsSuperuser,
    IReadOnlyList<string> Violations)
{
    public bool IsValid => Violations.Count == 0;
}

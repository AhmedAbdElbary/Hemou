namespace Hemou.Infrastructure.Admin.Rows;

internal sealed class ObservedPrincipalRow
{
    public string Principal { get; init; } = string.Empty;
    public string[] ObservedSources { get; init; } = [];
    public string ObservedRoleEvidence { get; init; } = string.Empty;
    public int ActivityCount { get; init; }
    public DateTimeOffset LastSeenAtUtc { get; init; }
}

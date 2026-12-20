namespace Hemou.Infrastructure.Admin.Rows;

internal sealed class PrincipalAclGrantRow
{
    public string Principal { get; init; } = string.Empty;
    public string GrantType { get; init; } = string.Empty;
    public string Target { get; init; } = string.Empty;
    public int ResourceCount { get; init; }
    public string Detail { get; init; } = string.Empty;
    public DateTimeOffset? UpdatedAtUtc { get; init; }
}

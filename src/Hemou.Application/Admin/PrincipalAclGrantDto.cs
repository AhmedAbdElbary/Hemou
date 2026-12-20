namespace Hemou.Application.Admin;

public sealed record PrincipalAclGrantDto(
    string Principal,
    string GrantType,
    string Target,
    int ResourceCount,
    string Detail,
    DateTimeOffset? UpdatedAtUtc);

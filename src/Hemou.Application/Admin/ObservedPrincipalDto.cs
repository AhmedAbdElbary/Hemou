namespace Hemou.Application.Admin;

public sealed record ObservedPrincipalDto(
    string Principal,
    IReadOnlyList<string> ObservedSources,
    string ObservedRoleEvidence,
    int ActivityCount,
    DateTimeOffset LastSeenAtUtc);

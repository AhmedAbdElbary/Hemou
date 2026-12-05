namespace Hemou.Infrastructure.Admin;

public sealed record AdminSourceDto(
    string Name,
    string Kind,
    string RootPath,
    string IndexProfile,
    IReadOnlyList<string> AllowedPrincipals,
    bool Enabled,
    DateTimeOffset UpdatedAtUtc);

namespace Hemou.Application.Identity.Contracts;

public sealed record CallerIdentityDto(
    string Subject,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Principals);

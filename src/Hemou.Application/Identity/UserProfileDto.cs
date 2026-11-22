namespace Hemou.Application.Identity;

public sealed record UserProfileDto(
    string Subject,
    string DisplayName,
    string? Email,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Groups,
    IReadOnlyList<string> Principals);

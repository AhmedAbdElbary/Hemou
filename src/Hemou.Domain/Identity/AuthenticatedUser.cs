using Hemou.SharedKernel;

namespace Hemou.Domain.Identity;

public sealed record AuthenticatedUser
{
    public AuthenticatedUser(
        string subject,
        string? displayName,
        string? email,
        IReadOnlyCollection<HemouRole> roles,
        IReadOnlyCollection<string> groups)
    {
        if (string.IsNullOrWhiteSpace(subject))
            throw new ArgumentException("Authenticated user subject cannot be empty.", nameof(subject));

        Subject = subject.Trim();
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? Subject : displayName.Trim();
        Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();

        var distinctRoles = roles.Distinct().ToArray();
        Roles = distinctRoles;

        var distinctGroups = groups
            .Where(g => !string.IsNullOrWhiteSpace(g))
            .Select(g => g.Trim().TrimStart('/'))
            .Where(g => g.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Groups = distinctGroups;

        UserPrincipal = new Principal(PrincipalKind.User, Subject);

        var all = new List<Principal>(1 + distinctGroups.Length + distinctRoles.Length)
        {
            UserPrincipal
        };
        all.AddRange(distinctGroups.Select(g => new Principal(PrincipalKind.Group, g)));
        all.AddRange(distinctRoles.Select(r => new Principal(PrincipalKind.Role, r.ToString())));
        AllPrincipals = all;
    }

    public string Subject { get; }
    public string DisplayName { get; }
    public string? Email { get; }
    public IReadOnlyList<HemouRole> Roles { get; }
    public IReadOnlyList<string> Groups { get; }
    public Principal UserPrincipal { get; }
    public IReadOnlyList<Principal> AllPrincipals { get; }

    public bool HasRole(HemouRole role) => Roles.Contains(role);

    public bool IsInAnyRole(params HemouRole[] roles) => roles.Any(HasRole);
}

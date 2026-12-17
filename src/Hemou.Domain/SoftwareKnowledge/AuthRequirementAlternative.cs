namespace Hemou.Domain.SoftwareKnowledge;

/// <summary>
/// One OR-alternative of a security requirement: every scheme in <see cref="Schemes"/> must be satisfied (AND).
/// An empty alternative (<c>{}</c>) means anonymous access is allowed as an alternative.
/// </summary>
public sealed record AuthRequirementAlternative
{
    public AuthRequirementAlternative(IEnumerable<AuthSchemeRequirement> schemes)
    {
        ArgumentNullException.ThrowIfNull(schemes);
        Schemes = schemes.OrderBy(s => s.SchemeName, StringComparer.Ordinal).ToArray();
    }

    public IReadOnlyList<AuthSchemeRequirement> Schemes { get; }

    public bool IsAnonymous => Schemes.Count == 0;
}
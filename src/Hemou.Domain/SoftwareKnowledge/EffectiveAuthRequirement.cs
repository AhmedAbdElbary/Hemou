namespace Hemou.Domain.SoftwareKnowledge;

/// <summary>
/// Effective authentication requirement of an API operation.
/// Missing security declarations resolve to <see cref="AuthRequirementKind.Unknown"/>, never to anonymous.
/// </summary>
public sealed record EffectiveAuthRequirement
{
    private EffectiveAuthRequirement(AuthRequirementKind kind, IReadOnlyList<AuthRequirementAlternative> alternatives)
    {
        Kind = kind;
        Alternatives = alternatives;
    }

    public static EffectiveAuthRequirement Unknown { get; } = new(AuthRequirementKind.Unknown, []);

    public static EffectiveAuthRequirement Anonymous { get; } = new(AuthRequirementKind.Anonymous, []);

    public AuthRequirementKind Kind { get; }

    /// <summary>OR-alternatives; each alternative is an AND-set of scheme requirements.</summary>
    public IReadOnlyList<AuthRequirementAlternative> Alternatives { get; }

    public bool AllowsAnonymous =>
        Kind == AuthRequirementKind.Anonymous || Alternatives.Any(a => a.IsAnonymous);

    /// <summary>
    /// Builds the requirement from an explicitly declared security list. An explicit empty list (<c>[]</c>)
    /// or a list containing only empty alternatives (<c>[{}]</c>) is anonymous.
    /// </summary>
    public static EffectiveAuthRequirement FromDeclared(IEnumerable<AuthRequirementAlternative> alternatives)
    {
        ArgumentNullException.ThrowIfNull(alternatives);
        var list = alternatives.ToArray();
        if (list.All(a => a.IsAnonymous))
            return Anonymous;

        return new EffectiveAuthRequirement(AuthRequirementKind.Requirements, list);
    }

    /// <summary>
    /// Applies inheritance: a declared operation-level list overrides the root; when the operation omits
    /// security the root list is inherited; when both are absent the result is <see cref="Unknown"/>.
    /// A <c>null</c> argument means "not declared"; an empty list means "declared as <c>[]</c>".
    /// </summary>
    public static EffectiveAuthRequirement Resolve(
        IReadOnlyList<AuthRequirementAlternative>? operationLevel,
        IReadOnlyList<AuthRequirementAlternative>? rootLevel)
    {
        if (operationLevel is not null)
            return FromDeclared(operationLevel);

        return rootLevel is not null ? FromDeclared(rootLevel) : Unknown;
    }
}
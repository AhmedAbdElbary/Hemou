namespace Hemou.Domain.SoftwareKnowledge.Graph;

/// <summary>
/// How a graph fact was obtained. Persisted lowercase. <see cref="Declared"/> comes from an explicit contract or
/// manifest declaration, <see cref="Inferred"/> from static code/manifest heuristics, and <see cref="Unresolved"/>
/// marks a dependency whose target could not be identified.
/// </summary>
public enum GraphProvenance
{
    Declared,
    Inferred,
    Unresolved
}
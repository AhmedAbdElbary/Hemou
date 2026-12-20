namespace Hemou.Domain.SoftwareKnowledge;

/// <summary>A single security scheme reference plus the scopes it requires.</summary>
public sealed record AuthSchemeRequirement
{
    public AuthSchemeRequirement(string schemeName, IEnumerable<string>? scopes = null)
    {
        if (string.IsNullOrWhiteSpace(schemeName))
            throw new ArgumentException("Scheme name cannot be empty.", nameof(schemeName));

        SchemeName = schemeName.Trim();
        Scopes = (scopes ?? []).Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    public string SchemeName { get; }
    public IReadOnlyList<string> Scopes { get; }
}
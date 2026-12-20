namespace Hemou.Domain.SoftwareKnowledge.Graph;

/// <summary>
/// One repository's claim about a canonical node (name, aliases, metadata, provenance, evidence). Visible node
/// metadata is derived only from assertions the caller is authorized to see.
/// </summary>
public sealed record NodeAssertion
{
    public NodeAssertion(
        CanonicalNodeKey key,
        string displayName,
        GraphProvenance provenance,
        double confidence,
        EvidenceLocator? evidence = null,
        IReadOnlyList<string>? aliases = null,
        string? metadataJson = null)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (string.IsNullOrWhiteSpace(displayName))
            throw new ArgumentException("Display name is required.", nameof(displayName));

        Key = key;
        DisplayName = displayName.Trim();
        Provenance = provenance;
        Confidence = GraphConfidence.Validate(confidence);
        Evidence = evidence;
        Aliases = (aliases ?? [])
            .Where(a => !string.IsNullOrWhiteSpace(a))
            .Select(a => a.Trim())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        MetadataJson = string.IsNullOrWhiteSpace(metadataJson) ? null : metadataJson;
    }

    public CanonicalNodeKey Key { get; }
    public GraphNodeKind Kind => Key.Kind;
    public string DisplayName { get; }
    public IReadOnlyList<string> Aliases { get; }
    public string? MetadataJson { get; }
    public EvidenceLocator? Evidence { get; }
    public GraphProvenance Provenance { get; }
    public double Confidence { get; }
}
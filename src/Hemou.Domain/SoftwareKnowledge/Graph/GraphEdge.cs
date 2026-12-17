namespace Hemou.Domain.SoftwareKnowledge.Graph;

/// <summary>
/// Directed, repository-owned relation. An edge reads "<see cref="From"/> depends on / interacts toward
/// <see cref="To"/>" (a service calls an endpoint, publishes to or consumes from a channel, owns an endpoint, an
/// endpoint/channel/event uses a payload schema, a service reads/writes a datastore). Impact (upstream) traversal
/// follows edges backwards. Every edge carries commit-pinned evidence.
/// </summary>
public sealed record GraphEdge
{
    public GraphEdge(
        CanonicalNodeKey from,
        CanonicalNodeKey to,
        GraphEdgeKind kind,
        GraphProtocol protocol,
        EvidenceLocator evidence,
        GraphProvenance provenance,
        double confidence)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        ArgumentNullException.ThrowIfNull(evidence);
        From = from;
        To = to;
        Kind = kind;
        Protocol = protocol;
        Evidence = evidence;
        Provenance = provenance;
        Confidence = GraphConfidence.Validate(confidence);
    }

    public CanonicalNodeKey From { get; }
    public CanonicalNodeKey To { get; }
    public GraphEdgeKind Kind { get; }
    public GraphProtocol Protocol { get; }
    public EvidenceLocator Evidence { get; }
    public GraphProvenance Provenance { get; }
    public double Confidence { get; }
    public bool IsSelfLoop => From == To;
}